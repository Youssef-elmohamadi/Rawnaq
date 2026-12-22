using System.Data;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Billing;
using Rawnaq.Application.Storage;
using Rawnaq.Domain.Billing;
using Rawnaq.Infrastructure.Accounts;
using Rawnaq.Infrastructure.Persistence;
using Rawnaq.Infrastructure.Projects;

namespace Rawnaq.Infrastructure.Billing;

internal sealed partial class BillingOperations(RawnaqDbContext database, MerchantTeam merchants, PlatformStaffAccess staff,
    ProjectBillingCatalog catalog, IFileStorage storage, TimeProvider time, IConfiguration configuration) :
    IMerchantBilling, IFinanceAdministration, IProcessingCredits, IPriceReadiness
{
    private const int PageSize = 24;
    private const long AmountLimit = 1_000_000_000;
    private DateTime Now => time.GetUtcNow().UtcDateTime;
    private DbSet<CreditWallet> Wallets => database.Set<CreditWallet>();
    private DbSet<CreditLedger> Ledger => database.Set<CreditLedger>();
    private DbSet<PurchaseRecord> Purchases => database.Set<PurchaseRecord>();
    private DbSet<ServicePrice> Rates => database.Set<ServicePrice>();
    private DbSet<QuoteRecord> Quotes => database.Set<QuoteRecord>();
    private DbSet<ReservationRecord> Reservations => database.Set<ReservationRecord>();
    private DbSet<TrialUse> Trial => database.Set<TrialUse>();

    private async Task<(long Actor, BillingAccess Access)?> MerchantAsync(long workspace, CancellationToken token)
    {
        if (workspace < 1 || await merchants.ReadIdentityAsync(token) is not { } actor ||
            await database.IsIdentityDeletionHeldAsync(actor, Now, token) || await database.IsTenantDeletionHeldAsync(workspace, Now, token))
            return null;
        var seat = await database.ActiveMerchantMemberships(actor).AsNoTracking().SingleOrDefaultAsync(row => row.AccountId == workspace, token);
        if (seat is null) return null;
        var balance = MerchantPermissions.Allows(seat.Role, MerchantPermission.ViewBalance, seat.Purchase, seat.Consume);
        var history = MerchantPermissions.Allows(seat.Role, MerchantPermission.ViewCreditHistory, seat.Purchase, seat.Consume);
        var open = !await database.IsTenantDeletionOpenAsync(workspace, token) && !await database.IsIdentityDeletionOpenAsync(actor, token);
        var purchase = open && MerchantPermissions.Allows(seat.Role, MerchantPermission.Purchase, seat.Purchase, seat.Consume);
        var consume = open && MerchantPermissions.Allows(seat.Role, MerchantPermission.Consume, seat.Purchase, seat.Consume);
        return (actor, new(balance, history, purchase, consume));
    }

    private async Task<bool> CanConsumeAsync(long workspace, long merchant, CancellationToken token)
    {
        if (await database.IsTenantDeletionOpenAsync(workspace, token) || await database.IsIdentityDeletionOpenAsync(merchant, token))
            return false;
        var seat = await database.ActiveMerchantMemberships(merchant).AsNoTracking().SingleOrDefaultAsync(row => row.AccountId == workspace, token);
        return seat is not null && MerchantPermissions.Allows(seat.Role, MerchantPermission.Consume, seat.Purchase, seat.Consume) &&
            await ConfirmedAsync(merchant, token);
    }

    private Task<bool> ConfirmedAsync(long merchant, CancellationToken token) => database.Users.AnyAsync(user =>
        user.Id == merchant && user.IsActive && user.EmailConfirmed && user.Kind == UserKind.Merchant, token);

    private async Task<bool> EligibleAsync(long merchant, CancellationToken token) =>
        await ConfirmedAsync(merchant, token) && await database.ActiveMerchantMemberships(merchant)
            .AnyAsync(row => row.Role == Rawnaq.Domain.Accounts.MerchantRole.Owner, token);

    private Task<int> LockWorkspaceAsync(long workspace, CancellationToken token) =>
        database.Database.ExecuteSqlInterpolatedAsync($"SELECT Id FROM Accounts WHERE Id = {workspace} FOR UPDATE", token);

    private Task<int> LockMerchantAsync(long actor, CancellationToken token) =>
        database.Database.ExecuteSqlInterpolatedAsync($"SELECT Id FROM AspNetUsers WHERE Id = {actor} FOR UPDATE", token);

    private async Task<CreditWallet?> LockedWalletAsync(long workspace, CancellationToken token)
    {
        await LockWorkspaceAsync(workspace, token);
        var wallet = await Wallets.SingleOrDefaultAsync(value => value.AccountId == workspace, token);
        if (wallet is not null || !await database.Accounts.AnyAsync(row => row.Id == workspace, token))
            return wallet;
        wallet = new(workspace);
        Wallets.Add(wallet);
        return wallet;
    }

    private async Task<BillingResult> InTransactionAsync(Func<Task<BillingResult>> action, CancellationToken token)
    {
        // Processing owns the encompassing job, output and credit transaction in this scope.
        if (database.Database.CurrentTransaction is not null) return await action();
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        try
        {
            var result = await action();
            if (!result.Succeeded)
            {
                database.ChangeTracker.Clear();
                return result;
            }
            await database.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return result;
        }
        catch (DbUpdateConcurrencyException)
        {
            database.ChangeTracker.Clear();
            return new("Billing.Conflict");
        }
        catch (DbUpdateException error) when (DatabaseProvider.IsDuplicateKey(error))
        {
            database.ChangeTracker.Clear();
            return new("Billing.Conflict");
        }
        catch (OverflowException)
        {
            database.ChangeTracker.Clear();
            return new("Billing.AmountInvalid");
        }
    }

    private CreditLedger Entry(CreditWallet wallet, CreditKind kind, long amount, string request, long actor, string reason,
        long? project = null, Guid? operation = null)
    {
        var entry = new CreditLedger
        {
            AccountId = wallet.AccountId, Kind = kind, Amount = amount, Before = wallet.Available,
            ReservedBefore = wallet.Reserved, Reference = Guid.NewGuid(), RequestKey = request, ActorId = actor,
            AtUtc = Now, Reason = reason, Operation = operation, ProjectId = project
        };
        wallet.Apply(kind, amount);
        entry.After = wallet.Available;
        entry.ReservedAfter = wallet.Reserved;
        Ledger.Add(entry);
        return entry;
    }

    private void Audit(long actor, long target, string entity, string action, string reason) =>
        database.AuditLog.Add(new PlatformAuditRecord
        {
            ActorId = actor, TargetId = target, EntityType = entity, Action = action, Reason = reason,
            AtUtc = Now, CorrelationId = Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N")
        });

    private static WalletTotals Totals(CreditWallet? wallet) => wallet is null ? new(0, 0, 0, 0, 0, 0) :
        new(wallet.Available, wallet.Reserved, wallet.Purchased, wallet.Consumed, wallet.Promotional, wallet.Refunded);
    private static string Json<T>(T value) => JsonSerializer.Serialize(value);
    private static T Read<T>(string value) => JsonSerializer.Deserialize<T>(value)!;
    private static string? Clean(string? value, int maximum)
    {
        value = value?.Trim();
        return value is { Length: > 0 } && value.Length <= maximum && !value.Any(char.IsControl) ? value : null;
    }

    private static string? Multiline(string? value, int maximum)
    {
        value = value?.Trim();
        return value is { Length: > 0 } && value.Length <= maximum && !value.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t'))
            ? value : null;
    }

    private static string? Currency(string? value) =>
        Clean(value, 3) is { Length: 3 } code && code.All(char.IsAsciiLetter) ? code.ToUpperInvariant() : null;

    private static bool Money(decimal value) => value >= 0 && value <= 999_999_999_999_999m && decimal.Round(value, 4) == value;

    private static async Task<BillingPage<T>> PageAsync<T>(IQueryable<T> rows, int page, CancellationToken token)
    {
        var total = await rows.CountAsync(token);
        var pages = Math.Max(1, (total + PageSize - 1) / PageSize);
        page = Math.Clamp(page, 1, pages);
        return new(await rows.Skip((page - 1) * PageSize).Take(PageSize).ToListAsync(token), page, pages, total);
    }
}
