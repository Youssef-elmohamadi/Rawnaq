using System.Text;
using System.Xml;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rawnaq.Application.Projects;
using Rawnaq.Domain.Projects;

namespace Rawnaq.Infrastructure.Projects;

internal sealed partial class ProjectService
{
    public async Task<IReadOnlyList<IntakeUpload>> UploadsAsync(long workspace, long project, CancellationToken token)
    {
        if (!await CanReadAsync(workspace, project, token)) return [];
        return await AvailableUploads(workspace, project).OrderBy(row => row.Id)
            .Select(row => new IntakeUpload(row.Id, row.Name, row.Kind, row.MappingVersion != null, row.Bytes)).ToListAsync(token);
    }

    public async Task<ProjectResult> UploadAsync(long workspace, long project, Guid operation, string name, Stream source,
        long? replacement, CancellationToken token)
    {
        if (await AccessAsync(workspace, token) is not { Edit: true }) return new("Project.Forbidden");
        if (operation == Guid.Empty || !ImportFiles.SafePath(name) || name.Contains('/')) return new("Project.FileName", Field: "Upload");
        if (await Projects(workspace).Where(row => row.Id == project).Select(row => (ProjectStep?)row.Step).SingleOrDefaultAsync(token)
            is not { } step) return new("Project.Missing");
        if (step < ProjectStep.Upload) return new("Project.PreferencesRequired");
        if (replacement is { } replacementId &&
            !await Uploads(workspace, project).AnyAsync(file => file.Id == replacementId, token))
            return new("Project.ReplaceKind", Field: "replacement");

        long? reservedId = null;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(30));
        token = deadline.Token;
        try
        {
            var kind = ImportFiles.Kind(name);
            await using var spool = ImportFiles.Temporary();
            var cap = kind switch
            {
                UploadKind.Image => limits.ImageBytes,
                UploadKind.Archive => limits.ArchiveBytes,
                _ => limits.CatalogBytes
            };
            var (bytes, digest) = await ImportFiles.CopyAsync(source, spool, cap, token);
            (string MediaType, byte[] Thumbnail)? uploadedImage = kind == UploadKind.Image ? ImportFiles.ReadImage(spool, limits) : null;
            if (kind == UploadKind.Catalog)
            {
                using var reader = new CatalogReader(spool, name, limits);
                var hasProducts = false;
                for (var sheet = 0; sheet < reader.Sheets.Count; sheet++)
                    hasProducts |= reader.Rows(sheet, token).Count() > 1;
                if (!hasProducts) throw new IntakeException("Project.FileEmpty");
            }

            await cleanup.RunForProjectAsync(workspace, project, 4, token);
            var (reservation, result) = await ReserveAsync(workspace, project, operation, name, kind, bytes, digest, replacement, token);
            if (reservation is null) return result;
            reservedId = reservation.Id;

            spool.Position = 0;
            await storage.PutAsync(reservation.StorageKey, spool, token);
            if (uploadedImage is { } single)
            {
                await AddStagedImageAsync(reservation, name, single.MediaType, digest, reservation.StorageKey, token);
                await SaveThumbnailAsync(reservation.StorageKey, single.Thumbnail, token);
            }
            if (kind == UploadKind.Archive)
            {
                using var archive = ImportFiles.OpenZip(spool, limits);
                var count = 0;
                long expanded = 0;
                foreach (var entry in archive.Entries)
                {
                    token.ThrowIfCancellationRequested();
                    if (entry.FullName.EndsWith('/')) continue;
                    if (!ImportFiles.IsImage(entry.Name)) throw new IntakeException("Project.ArchiveImagesOnly");
                    if (++count > limits.Images) throw new IntakeException("Project.ImageLimit");
                    await using var image = ImportFiles.Temporary();
                    await using var input = entry.Open();
                    var (size, imageDigest) = await ImportFiles.CopyAsync(input, image, Math.Min(limits.ImageBytes, limits.ExpandedBytes - expanded), token);
                    expanded += size;
                    var (type, thumbnail) = ImportFiles.ReadImage(image, limits);
                    var key = StorageKey();
                    await AddStagedImageAsync(reservation, entry.FullName, type, imageDigest, key, token);
                    image.Position = 0;
                    await storage.PutAsync(key, image, token);
                    await SaveThumbnailAsync(key, thumbnail, token);
                }
                if (count == 0) throw new IntakeException("Project.ArchiveImagesOnly");
            }

            return await PublishAsync(workspace, project, reservation.Id, replacement, token);
        }
        catch (IntakeException error) { return new(error.Key, Field: "Upload"); }
        catch (Exception error) when (InvalidFile(error)) { return new("Project.FileInvalid", Field: "Upload"); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Private catalog file could not be saved.");
            return new("Project.StorageUnavailable", Field: "Upload");
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            return new("Project.UploadRetry", Field: "Upload");
        }
        finally
        {
            if (reservedId is { } id) await cleanup.ExpirePendingAsync(workspace, project, id);
        }
    }

    private async Task SaveThumbnailAsync(string originalKey, byte[] bytes, CancellationToken token)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        await storage.PutAsync(ImportFiles.ThumbnailKey(originalKey), stream, token);
    }

    private async Task<(CatalogUpload? Upload, ProjectResult Result)> ReserveAsync(long workspace, long project, Guid operation,
        string name, UploadKind kind, long bytes, string digest, long? replacement, CancellationToken token)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await LockAsync(workspace, token);
        if (await AuthorizeAsync(workspace, token) is not { Access.Edit: true }) return (null, new("Project.Forbidden"));
        var row = await Projects(workspace).AsNoTracking().SingleOrDefaultAsync(value => value.Id == project, token);
        if (row is null) return (null, new("Project.Missing"));
        if (!CanChangeIntake(row)) return (null, new("Project.ReadOnly"));
        var uploads = Uploads(workspace, project);
        var prior = await uploads.AsNoTracking().SingleOrDefaultAsync(file => file.Operation == operation, token);
        if (prior is not null)
            return (null, prior.State == UploadState.Available && prior.Digest == digest
                ? new(Id: prior.Id) : new("Project.UploadRetry", Field: "Upload"));
        var previous = await AvailableUploads(workspace, project).AsNoTracking().SingleOrDefaultAsync(file => file.Id == replacement, token);
        if (replacement.HasValue && (previous is null || previous.Kind != kind)) return (null, new("Project.ReplaceKind", Field: "replacement"));
        var duplicate = await DuplicateAsync(uploads, kind, name, digest, token);
        if (duplicate is not null)
            return (null, replacement.HasValue && duplicate != replacement
                ? new("Project.ReplaceDuplicate", Field: "replacement") : new(Id: duplicate));
        if (await uploads.CountAsync(file => file.Id != replacement &&
                (file.State == UploadState.Available || file.State == UploadState.Pending), token) >= limits.Assets)
            return (null, new("Project.UploadLimit", Field: "Upload"));
        var reserved = new CatalogUpload
        {
            AccountId = workspace, ProjectId = project, Name = name, Operation = operation, Bytes = bytes, Kind = kind,
            StorageKey = StorageKey(), Digest = digest, ExpiresAtUtc = Now.AddHours(24), State = UploadState.Pending
        };
        database.Add(reserved);
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        database.Entry(reserved).State = EntityState.Detached;
        return (reserved, new());
    }

    private static Task<long?> DuplicateAsync(IQueryable<CatalogUpload> uploads, UploadKind kind, string name, string digest, CancellationToken token) =>
        uploads.Where(file => file.State == UploadState.Available && file.Kind == kind && file.Digest == digest &&
                (kind != UploadKind.Image || file.Name == name)).OrderBy(file => file.Id).Select(file => (long?)file.Id).FirstOrDefaultAsync(token);

    private async Task AddStagedImageAsync(CatalogUpload upload, string path, string mediaType, string digest, string key, CancellationToken token)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await LockAsync(upload.AccountId, token);
        if (!await Uploads(upload.AccountId, upload.ProjectId).AnyAsync(row => row.Id == upload.Id &&
                row.State == UploadState.Pending && row.ExpiresAtUtc > Now, token))
            throw new IntakeException("Project.UploadRetry");

        var image = new CatalogImage
        {
            AccountId = upload.AccountId, ProjectId = upload.ProjectId, UploadId = upload.Id,
            Name = path, StorageKey = key, MediaType = mediaType, Digest = digest
        };
        database.Add(image);
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        database.Entry(image).State = EntityState.Detached;
    }

    private async Task<ProjectResult> PublishAsync(long workspace, long project, long upload, long? replacement, CancellationToken token)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await LockAsync(workspace, token);
        if (await AuthorizeAsync(workspace, token) is not { Access.Edit: true } actor) return new("Project.Forbidden");
        var row = await Projects(workspace).SingleOrDefaultAsync(value => value.Id == project, token);
        if (row is null) return new("Project.Missing");
        if (!CanChangeIntake(row)) return new("Project.ReadOnly");
        var uploads = Uploads(workspace, project);
        var file = await uploads.SingleOrDefaultAsync(value => value.Id == upload, token);
        if (file is null || file.State != UploadState.Pending || file.ExpiresAtUtc <= Now) return new("Project.UploadRetry");
        var previous = await AvailableUploads(workspace, project).SingleOrDefaultAsync(value => value.Id == replacement, token);
        if (replacement.HasValue && (previous is null || previous.Kind != file.Kind)) return new("Project.ReplaceKind", Field: "replacement");
        var duplicate = await DuplicateAsync(uploads, file.Kind, file.Name, file.Digest!, token);
        if (duplicate is not null)
            return replacement.HasValue && duplicate != replacement ? new("Project.ReplaceDuplicate", Field: "replacement") : new(Id: duplicate);
        var added = await RemoveDuplicateImagesAsync(workspace, project, upload, replacement, token);
        if (await Images(workspace, project).CountAsync(image => image.UploadId != replacement, token) + added > limits.Images)
            return new("Project.ImageLimit", Field: "Upload");

        if (previous is not null)
        {
            await ApplyProductRemovalAsync(workspace, project, Products(workspace, project).Where(value => value.UploadId == previous.Id), token);
            await ResetAutomaticAsync(workspace, project, token);
            previous.State = UploadState.Removed;
        }
        file.State = UploadState.Available;
        var needsMapping = file.Kind == UploadKind.Catalog || await PendingMappingAsync(workspace, project, token, replacement ?? 0);
        row.UpdateIntake(ProjectStep.Mapping, needsMapping);
        row.Touch(Now);
        Audit(actor.Actor, project, replacement.HasValue ? "ProjectUploadReplaced" : "ProjectUploadAdded");
        await database.SaveChangesAsync(token);
        if (!needsMapping) await MatchImagesAsync(workspace, project, token);
        await transaction.CommitAsync(token);
        return new(Id: upload);
    }

    public Task<ProjectResult> RemoveUploadAsync(long workspace, long project, long upload, Guid version, CancellationToken token) =>
        ChangeAsync(workspace, project, version, "ProjectUploadRemoved", async (row, cancellation) =>
        {
            if (!CanChangeIntake(row)) return new("Project.ReadOnly");
            var file = await AvailableUploads(workspace, project).SingleOrDefaultAsync(value => value.Id == upload, cancellation);
            if (file is null) return new("Project.Missing");
            await ApplyProductRemovalAsync(workspace, project, Products(workspace, project).Where(value => value.UploadId == upload), cancellation);
            file.State = UploadState.Removed;
            await database.SaveChangesAsync(cancellation);
            await ResetAutomaticAsync(workspace, project, cancellation);
            var pending = await PendingMappingAsync(workspace, project, cancellation);
            if (!pending) await MatchImagesAsync(workspace, project, cancellation);
            row.UpdateIntake(pending ? ProjectStep.Mapping : ProjectStep.Review, pending);
            return new();
        }, token);

    private Task<bool> PendingMappingAsync(long workspace, long project, CancellationToken token, long except = 0) =>
        AvailableUploads(workspace, project).AnyAsync(file => file.Id != except &&
            file.Kind == UploadKind.Catalog && file.MappingVersion == null, token);

    private static bool CanChangeIntake(Project row) => row.CanEdit && row.Step >= ProjectStep.Upload;

    private static string StorageKey() => "project-" + Guid.NewGuid().ToString("N");
    private static bool InvalidFile(Exception error) =>
        error is InvalidDataException or FormatException or XmlException or DecoderFallbackException or EndOfStreamException;

    private async Task<int> RemoveDuplicateImagesAsync(long workspace, long project, long upload, long? replacement, CancellationToken token)
    {
        var incoming = database.Set<CatalogImage>().Where(row => row.AccountId == workspace && row.ProjectId == project && row.UploadId == upload);
        var existing = Images(workspace, project).Where(row => row.UploadId != replacement);
        var count = 0;
        long cursor = 0;
        while (true)
        {
            var batch = await incoming.Where(row => row.Id > cursor).OrderBy(row => row.Id).Take(64)
                .Select(row => new { row.Id, Duplicate = existing.Any(image => image.Digest == row.Digest && image.Name == row.Name) })
                .ToListAsync(token);
            if (batch.Count == 0) return count;
            cursor = batch[^1].Id;
            var duplicates = batch.Where(row => row.Duplicate).Select(row => row.Id).ToArray();
            if (duplicates.Length != 0)
                await incoming.Where(row => duplicates.Contains(row.Id))
                    .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Removed, true), token);
            count += batch.Count - duplicates.Length;
        }
    }
}
