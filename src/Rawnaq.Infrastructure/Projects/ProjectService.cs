using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Projects;
using Rawnaq.Application.Storage;
using Rawnaq.Application.Stores;
using Rawnaq.Domain.Projects;
using Rawnaq.Domain.Stores;
using Rawnaq.Infrastructure.Accounts;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure.Projects;

internal sealed partial class ProjectService(RawnaqDbContext database, MerchantTeam team, IFileStorage storage,
    IConfiguration configuration, TimeProvider time, ILogger<ProjectService> logger, CatalogUploadCleanup cleanup) : IProjects
{
    private const int PageSize = 24;
    private readonly IntakeLimits limits = new(configuration);
    private DateTime Now => time.GetUtcNow().UtcDateTime;
    public IntakePolicy Policy => new(limits.CatalogBytes, limits.ImageBytes, limits.ArchiveBytes);
    private IQueryable<Project> Projects(long workspace) => database.Set<Project>().Where(row => row.AccountId == workspace);
    private IQueryable<Store> ActiveStores(long workspace) => database.Stores.Where(row => row.AccountId == workspace && !row.Archived);
    private IQueryable<CatalogUpload> Uploads(long workspace, long project) =>
        database.Set<CatalogUpload>().Where(row => row.AccountId == workspace && row.ProjectId == project);
    private IQueryable<CatalogUpload> AvailableUploads(long workspace, long project) =>
        Uploads(workspace, project).Where(row => row.State == UploadState.Available);
    private IQueryable<CatalogProduct> Products(long workspace, long project) =>
        database.Set<CatalogProduct>().Where(row => row.AccountId == workspace && row.ProjectId == project && !row.Removed);
    private IQueryable<CatalogImage> Images(long workspace, long project) =>
        database.Set<CatalogImage>().Where(image => image.AccountId == workspace && image.ProjectId == project && !image.Removed &&
            AvailableUploads(workspace, project).Any(upload => upload.Id == image.UploadId));
    private IQueryable<CatalogMatchKey> Keys(long workspace, long project) =>
        database.Set<CatalogMatchKey>().Where(row => row.AccountId == workspace && row.ProjectId == project);

    private async Task<(long Actor, ProjectAccess Access)?> AuthorizeAsync(long workspace, CancellationToken token)
    {
        if (workspace <= 0 || await team.ReadIdentityAsync(token) is not { } actor ||
            await database.IsIdentityDeletionHeldAsync(actor, Now, token) ||
            await database.IsTenantDeletionHeldAsync(workspace, Now, token))
            return null;

        var seat = await database.ActiveMerchantMemberships(actor).AsNoTracking()
            .Where(row => row.AccountId == workspace)
            .Select(row => new { row.Role, row.Purchase, row.Consume }).SingleOrDefaultAsync(token);
        if (seat is null || !MerchantPermissions.Allows(seat.Role, MerchantPermission.View, seat.Purchase, seat.Consume))
            return null;

        var readOnly = await database.IsTenantDeletionOpenAsync(workspace, token);
        return (actor, new(
            !readOnly && MerchantPermissions.Allows(seat.Role, MerchantPermission.Edit, seat.Purchase, seat.Consume),
            !readOnly && MerchantPermissions.Allows(seat.Role, MerchantPermission.ManageStores, seat.Purchase, seat.Consume)));
    }

    public async Task<ProjectAccess?> AccessAsync(long workspace, CancellationToken token) =>
        (await AuthorizeAsync(workspace, token))?.Access;

    public async Task<IReadOnlyList<ProjectStore>> StoresAsync(long workspace, string? search, long? selected, CancellationToken token,
        bool activeOnly = true)
    {
        if (await AccessAsync(workspace, token) is null) return [];
        var stores = database.Stores.AsNoTracking().Where(row => row.AccountId == workspace && (!activeOnly || !row.Archived));
        var filtered = CleanSearch(search) is { } term ? stores.Where(row => row.Name.Contains(term)) : stores;
        var options = await filtered.OrderBy(row => row.Name).ThenBy(row => row.Id).Take(40)
            .Select(row => new ProjectStore(row.Id, row.Name)).ToListAsync(token);
        if (selected is { } id && options.All(option => option.Id != id))
        {
            var extra = await stores.Where(row => row.Id == id).Select(row => new ProjectStore(row.Id, row.Name)).SingleOrDefaultAsync(token);
            if (extra is not null)
            {
                if (options.Count == 40) options.RemoveAt(options.Count - 1);
                options.Insert(0, extra);
            }
        }
        return options;
    }

    public async Task<ProjectPage?> ListAsync(long workspace, ProjectQuery input, CancellationToken token)
    {
        if (await AccessAsync(workspace, token) is not { } access) return null;
        var rows = Projects(workspace).AsNoTracking();
        if (input.Status is { } status && Enum.IsDefined(status)) rows = rows.Where(row => row.Status == status);
        if (input.Store is { } store) rows = rows.Where(row => row.StoreId == store);
        if (CleanSearch(input.Search) is { } term) rows = rows.Where(row => row.Name.Contains(term));
        if (input.CreatedFrom is { } from)
        {
            var start = from.ToDateTime(TimeOnly.MinValue);
            rows = rows.Where(row => row.CreatedAtUtc >= start);
        }
        if (input.CreatedThrough is { } through && through < DateOnly.MaxValue)
        {
            var end = through.AddDays(1).ToDateTime(TimeOnly.MinValue);
            rows = rows.Where(row => row.CreatedAtUtc < end);
        }
        var total = await rows.CountAsync(token);
        var (page, pages) = Pagination(total, input.Page);
        var sorted = input.Sort switch
        {
            ProjectSort.Name => rows.OrderBy(row => row.Name).ThenBy(row => row.Id),
            ProjectSort.Created => rows.OrderByDescending(row => row.CreatedAtUtc).ThenByDescending(row => row.Id),
            _ => rows.OrderByDescending(row => row.UpdatedAtUtc).ThenByDescending(row => row.Id)
        };
        var items = await ProjectRows(sorted.Skip((page - 1) * PageSize).Take(PageSize), workspace).ToListAsync(token);
        var hasActiveStore = await ActiveStores(workspace).AnyAsync(token);
        return new(access, items, page, pages, total) { HasActiveStore = hasActiveStore };
    }

    private IQueryable<ProjectRow> ProjectRows(IQueryable<Project> query, long workspace) =>
        query.Select(project => new ProjectRow(project.Id, project.StoreId,
            database.Stores.Where(store => store.AccountId == workspace && store.Id == project.StoreId).Select(store => store.Name).First(),
            project.Name, project.Status, project.Step,
            database.Set<CatalogProduct>().Count(row => row.AccountId == workspace && row.ProjectId == project.Id && !row.Removed),
            database.Set<CatalogImage>().Count(row => row.AccountId == workspace && row.ProjectId == project.Id && !row.Removed &&
                database.Set<CatalogUpload>().Any(file => file.AccountId == row.AccountId && file.ProjectId == row.ProjectId &&
                    file.Id == row.UploadId && file.State == UploadState.Available)),
            project.CreatedAtUtc, project.UpdatedAtUtc));

    public async Task<ProjectView?> ReadAsync(long workspace, long project, CancellationToken token)
    {
        if (await AccessAsync(workspace, token) is not { } access) return null;
        var query = Projects(workspace).AsNoTracking().Where(row => row.Id == project);
        var data = await query.Select(row => new
        {
            Project = row,
            Creator = database.Users.Where(user => user.Id == row.CreatedBy).Select(user => user.DisplayName).SingleOrDefault()
        }).SingleOrDefaultAsync(token);
        if (data is null) return null;
        var summary = await ProjectRows(query, workspace).SingleOrDefaultAsync(token);
        var value = data.Project;
        return summary is null ? null : new(access, summary, value.Description, data.Creator ?? "", value.Version,
            value.Enhancements, value.Brand, value.Overrides, value.ConfirmedAtUtc);
    }

    public async Task<ProjectResult> SaveAsync(long workspace, long? project, Guid version, ProjectInput input, CancellationToken token)
    {
        if (await AccessAsync(workspace, token) is not { Edit: true }) return new("Project.Forbidden");
        if (version == Guid.Empty) return new("Project.Stale");
        if (string.IsNullOrWhiteSpace(input.Name)) return new("Project.NameRequired", Field: "Name");
        var validation = StoreValidation.Validate(new(input.Name, null, null, null, input.Description,
            new(null, null, null, null, null, null)), identity: true);
        if (validation.FirstOrDefault() is { Key: not null } issue) return new(issue.Value, Field: issue.Key);
        var name = input.Name!.Trim();
        var description = StoreValidation.Clean(input.Description);

        if (project is { } id)
            return await ChangeAsync(workspace, id, version, "ProjectUpdated", (row, _) =>
            {
                if (row.Status != ProjectStatus.Draft) return Task.FromResult(new ProjectResult("Project.ReadOnly"));
                row.Edit(name, description);
                return Task.FromResult(new ProjectResult());
            }, token);

        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await LockAsync(workspace, token);
        if (await AuthorizeAsync(workspace, token) is not { Access.Edit: true } actor) return new("Project.Forbidden");
        var existing = await Projects(workspace).Where(row => row.CreationKey == version)
            .Select(row => new { row.Id, row.StoreId }).SingleOrDefaultAsync(token);
        if (existing is not null)
            return existing.StoreId == input.StoreId ? new(Id: existing.Id) : new("Project.StoreRequired", Field: "StoreId");
        var store = await ActiveStores(workspace).AsNoTracking().SingleOrDefaultAsync(row => row.Id == input.StoreId, token);
        if (store is null) return new("Project.StoreRequired", Field: "StoreId");
        var projectRow = new Project(workspace, store.Id, actor.Actor, version, name, description, store.Profile, Now);
        database.Add(projectRow);
        await database.SaveChangesAsync(token);
        Audit(actor.Actor, projectRow.Id, "ProjectCreated");
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return new(Id: projectRow.Id);
    }

    public Task<ProjectResult> PreferencesAsync(long workspace, long project, Guid version, Enhancement enhancements,
        StoreProfile profile, CancellationToken token) =>
        ChangeAsync(workspace, project, version, "ProjectPreferencesSaved", (row, _) =>
        {
            if (!row.CanEdit || row.Status == ProjectStatus.ReadyForProcessing)
                return Task.FromResult(new ProjectResult("Project.ReadOnly"));
            var all = Enum.GetValues<Enhancement>().Aggregate(Enhancement.None, (left, right) => left | right);
            if (enhancements == Enhancement.None || (enhancements & ~all) != 0)
                return Task.FromResult(new ProjectResult("Project.PreferencesRequired", Field: "Enhancements"));
            var validation = StoreValidation.Validate(new(null, null, null, null, null, profile), identity: false);
            if (validation.FirstOrDefault() is { Key: not null } issue)
                return Task.FromResult(new ProjectResult(issue.Value, Field: issue.Key));
            if (enhancements.HasFlag(Enhancement.GenerateContent) && (profile.Language ?? row.Brand.Language) is null)
                return Task.FromResult(new ProjectResult("Project.LanguageRequired", Field: "Language"));
            row.SetPreferences(enhancements, StoreValidation.Normalize(profile));
            return Task.FromResult(new ProjectResult());
        }, token);

    public Task<ProjectResult> ArchiveAsync(long workspace, long project, Guid version, bool archive, CancellationToken token) =>
        ChangeAsync(workspace, project, version, archive ? "ProjectArchived" : "ProjectRestored", (row, _) =>
        {
            if (archive ? !row.CanEdit : row.Status != ProjectStatus.Archived) return Task.FromResult(new ProjectResult("Project.ReadOnly"));
            row.SetArchived(archive);
            return Task.FromResult(new ProjectResult());
        }, token);

    private async Task<ProjectResult> ChangeAsync(long workspace, long project, Guid version, string action,
        Func<Project, CancellationToken, Task<ProjectResult>> apply, CancellationToken token, bool repeatConfirmation = false)
    {
        if (await AccessAsync(workspace, token) is not { Edit: true }) return new("Project.Forbidden");
        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await LockAsync(workspace, token);
        if (await AuthorizeAsync(workspace, token) is not { Access.Edit: true } actor) return new("Project.Forbidden");
        var row = await Projects(workspace).SingleOrDefaultAsync(value => value.Id == project, token);
        if (row is null) return new("Project.Missing");
        if (repeatConfirmation && row.Status == ProjectStatus.ReadyForProcessing) return new(Id: row.Id);
        if (row.Version != version) return new("Project.Stale");
        var result = await apply(row, token);
        if (result.Error is not null) return result;
        row.Touch(Now);
        Audit(actor.Actor, row.Id, action);
        try { await database.SaveChangesAsync(token); }
        catch (DbUpdateConcurrencyException) { return new("Project.Stale"); }
        await transaction.CommitAsync(token);
        return new(Id: result.Id ?? row.Id);
    }

    private Task<int> LockAsync(long workspace, CancellationToken token) => database.Database.ExecuteSqlInterpolatedAsync(
        $"SELECT Id FROM Accounts WHERE Id = {workspace} FOR UPDATE", token);

    private async Task<bool> CanReadAsync(long workspace, long project, CancellationToken token) =>
        await AccessAsync(workspace, token) is not null && await Projects(workspace).AnyAsync(row => row.Id == project, token);

    private void Audit(long actor, long project, string action) => database.AuditLog.Add(new PlatformAuditRecord
    {
        ActorId = actor, TargetId = project, EntityType = "Project", Action = action, Reason = "CatalogIntake",
        AtUtc = Now, CorrelationId = Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N")
    });

    private static (int Page, int Pages) Pagination(int total, int page)
    {
        var pages = Math.Max(1, (total + PageSize - 1) / PageSize);
        return (Math.Clamp(page, 1, pages), pages);
    }

    private static string? CleanSearch(string? search) => search?.Length <= 160 ? StoreValidation.Clean(search) : null;
}
