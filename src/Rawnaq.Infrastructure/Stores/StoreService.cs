using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Storage;
using Rawnaq.Application.Stores;
using Rawnaq.Domain.Stores;
using Rawnaq.Infrastructure.Accounts;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure.Stores;

internal sealed class StoreService(RawnaqDbContext database, MerchantTeam team, IFileStorage files,
    TimeProvider time, ILogger<StoreService> logger) : IStores
{
    private const int PageSize = 12;

    private async Task<(long Actor, StoreAccess Access)?> AuthorizeAsync(long workspace, CancellationToken token)
    {
        if (workspace <= 0 || await team.ReadIdentityAsync(token) is not { } actor ||
            await database.IsIdentityDeletionHeldAsync(actor, Now, token) ||
            await database.IsTenantDeletionHeldAsync(workspace, Now, token))
            return null;
        var membership = await (from seat in database.ActiveMerchantMemberships(actor).AsNoTracking()
                                join account in database.Accounts on seat.AccountId equals account.Id
                                where seat.AccountId == workspace
                                select new { seat.Role, seat.Purchase, seat.Consume, account.DisplayName }).SingleOrDefaultAsync(token);
        if (membership is null || !MerchantPermissions.Allows(membership.Role, MerchantPermission.View, membership.Purchase, membership.Consume))
            return null;

        var readOnly = await database.IsTenantDeletionOpenAsync(workspace, token);
        return (actor, new StoreAccess(membership.DisplayName,
            !readOnly && MerchantPermissions.Allows(membership.Role, MerchantPermission.ManageStores, membership.Purchase, membership.Consume),
            !readOnly && MerchantPermissions.Allows(membership.Role, MerchantPermission.EditStoreBrand, membership.Purchase, membership.Consume)));
    }

    public async Task<StoreAccess?> AccessAsync(long workspace, CancellationToken cancellationToken) =>
        (await AuthorizeAsync(workspace, cancellationToken))?.Access;

    public async Task<StoreList?> ListAsync(long workspace, StoreQuery input, CancellationToken cancellationToken)
    {
        var access = await AccessAsync(workspace, cancellationToken);
        if (access is null) return null;
        var query = InWorkspace(workspace).AsNoTracking();
        if (input.Status != StoreStatus.All) query = query.Where(s => s.Archived == (input.Status == StoreStatus.Archived));
        if (input.Platform is { } platform) query = query.Where(s => s.Platform == platform);
        if (input.Search is { Length: > 0 and <= 160 } search)
            query = query.Where(s => s.Name.Contains(search) || (s.Category != null && s.Category.Contains(search)));

        var total = await query.CountAsync(cancellationToken);
        var pages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
        var page = Math.Clamp(input.Page, 1, pages);
        var sorted = input.Sort switch
        {
            StoreSort.Name => query.OrderBy(s => s.Name).ThenBy(s => s.Id),
            StoreSort.Newest => query.OrderByDescending(s => s.CreatedAtUtc).ThenByDescending(s => s.Id),
            _ => query.OrderByDescending(s => s.UpdatedAtUtc).ThenByDescending(s => s.Id)
        };
        var items = await sorted.Skip((page - 1) * PageSize).Take(PageSize)
            .Select(s => new StoreSummary(s.Id, s.Name, s.Website, s.Platform, s.Category, s.LogoKey != null, s.Archived, s.Version))
            .ToListAsync(cancellationToken);
        return new(access, items, page, pages);
    }

    public async Task<StoreView?> ReadAsync(long workspace, long store, CancellationToken cancellationToken)
    {
        var access = await AccessAsync(workspace, cancellationToken);
        if (access is null) return null;
        var value = await InWorkspace(workspace).AsNoTracking().SingleOrDefaultAsync(s => s.Id == store, cancellationToken);
        return value is null ? null : new(access, new(
            new(value.Id, value.Name, value.Website, value.Platform, value.Category, value.LogoKey != null, value.Archived, value.Version),
            value.Description, value.Profile, value.CreatedAtUtc, value.UpdatedAtUtc));
    }

    public async Task<Stream?> OpenLogoAsync(long workspace, long store, CancellationToken cancellationToken)
    {
        if (await AccessAsync(workspace, cancellationToken) is null) return null;
        var key = await InWorkspace(workspace).Where(s => s.Id == store).Select(s => s.LogoKey)
            .SingleOrDefaultAsync(cancellationToken);
        if (key is null) return null;
        try { return await files.OpenAsync(key, cancellationToken); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Store logo could not be read from private storage.");
            return null;
        }
    }

    public async Task<StoreWrite> SaveAsync(long workspace, long? store, Guid version, StoreInput input, Stream? logo,
        bool removeLogo, CancellationToken cancellationToken)
    {
        var access = await AccessAsync(workspace, cancellationToken);
        if (!CanSave(access, store)) return new(StoreOutcome.Forbidden);
        if (version == Guid.Empty) return new(StoreOutcome.Conflict);
        var issues = StoreValidation.Validate(input, access!.Manage);
        if (issues.Count > 0) return new(StoreOutcome.Invalid, Errors: issues);
        if (logo is not null && removeLogo) return LogoError("Store.LogoChoice");

        string? staged = null;
        string? previous = null;
        var commitStarted = false;
        var committed = false;
        try
        {
            if (logo is not null)
            {
                var (image, error) = await StoreLogo.ReadAsync(logo, cancellationToken);
                if (image is null) return LogoError(error!);
                await using (image)
                {
                    staged = Guid.NewGuid().ToString("N");
                    try { await files.PutAsync(staged, image, cancellationToken); }
                    catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
                    {
                        logger.LogWarning("Store logo could not be saved to private storage.");
                        return new(StoreOutcome.StorageUnavailable);
                    }
                }
            }

            await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
            await LockWorkspaceAsync(workspace, cancellationToken);
            var authorized = await AuthorizeAsync(workspace, cancellationToken);
            if (authorized is not { } actor || !CanSave(actor.Access, store)) return new(StoreOutcome.Forbidden);
            if (actor.Access.Manage != access.Manage) return new(StoreOutcome.Conflict);
            Store row;
            if (store is { } id)
            {
                var current = await InWorkspace(workspace).SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
                if (current is null) return new(StoreOutcome.Missing);
                if (current.Archived || current.Version != version) return new(StoreOutcome.Conflict);
                row = current;
            }
            else
            {
                var existing = await InWorkspace(workspace).Where(s => s.CreationKey == version)
                    .Select(s => (long?)s.Id).SingleOrDefaultAsync(cancellationToken);
                if (existing is not null) return new(StoreOutcome.Saved, existing);
                row = new Store(workspace, version, input.Name!.Trim(), Now);
                database.Stores.Add(row);
            }

            if (actor.Access.Manage)
                row.SetIdentity(input.Name!.Trim(), StoreValidation.Clean(input.Website), input.Platform,
                    StoreValidation.Clean(input.Category), StoreValidation.Clean(input.Description));
            previous = row.LogoKey;
            row.SetProfile(StoreValidation.Normalize(input.Profile), removeLogo ? null : staged ?? previous);
            row.Touch(Now);
            await database.SaveChangesAsync(cancellationToken);
            Audit(actor.Actor, row.Id, store.HasValue ? "StoreUpdated" : "StoreCreated");
            await database.SaveChangesAsync(cancellationToken);
            commitStarted = true;
            await transaction.CommitAsync(cancellationToken);
            committed = true;
            return new(StoreOutcome.Saved, row.Id);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(StoreOutcome.Conflict);
        }
        finally
        {
            if (!commitStarted) await CleanupLogoAsync(staged);
            if (committed && (staged is not null || removeLogo)) await CleanupLogoAsync(previous);
        }
    }

    public async Task<StoreWrite> ArchiveAsync(long workspace, long store, Guid version, bool archived, CancellationToken cancellationToken)
    {
        if ((await AccessAsync(workspace, cancellationToken))?.Manage != true) return new(StoreOutcome.Forbidden);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await LockWorkspaceAsync(workspace, cancellationToken);
        var authorized = await AuthorizeAsync(workspace, cancellationToken);
        if (authorized is not { } actor || !actor.Access.Manage) return new(StoreOutcome.Forbidden);
        var row = await InWorkspace(workspace).SingleOrDefaultAsync(s => s.Id == store, cancellationToken);
        if (row is null) return new(StoreOutcome.Missing);
        if (row.Version != version) return new(StoreOutcome.Conflict);
        if (row.Archived == archived) return new(StoreOutcome.Saved, row.Id);
        row.SetArchived(archived);
        row.Touch(Now);
        Audit(actor.Actor, row.Id, archived ? "StoreArchived" : "StoreRestored");
        try { await database.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateConcurrencyException) { return new(StoreOutcome.Conflict); }
        await transaction.CommitAsync(cancellationToken);
        return new(StoreOutcome.Saved, row.Id);
    }

    private IQueryable<Store> InWorkspace(long workspace) => database.Stores.Where(s => s.AccountId == workspace);
    private DateTime Now => time.GetUtcNow().UtcDateTime;
    private static bool CanSave(StoreAccess? access, long? store) => store.HasValue ? access?.EditBrand == true : access?.Manage == true;
    private static StoreWrite LogoError(string error) => new(StoreOutcome.Invalid, Errors: new Dictionary<string, string> { ["Logo"] = error });

    private Task<int> LockWorkspaceAsync(long workspace, CancellationToken token) => database.Database.ExecuteSqlInterpolatedAsync(
        $"SELECT Id FROM Accounts WHERE Id = {workspace} FOR UPDATE", token);

    private void Audit(long actor, long store, string action) => database.AuditLog.Add(new PlatformAuditRecord
    {
        ActorId = actor, TargetId = store, EntityType = "Store", Action = action, Reason = "StoreManagement",
        AtUtc = Now, CorrelationId = Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N")
    });

    private async Task CleanupLogoAsync(string? key)
    {
        if (key is null) return;
        try { await files.DeleteAsync(key, CancellationToken.None); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("A superseded store logo could not be removed from private storage.");
        }
    }
}
