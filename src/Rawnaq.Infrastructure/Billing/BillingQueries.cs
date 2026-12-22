using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Billing;
using Rawnaq.Domain.Billing;
using Rawnaq.Domain.Projects;
using Rawnaq.Infrastructure.Accounts;

namespace Rawnaq.Infrastructure.Billing;

internal sealed partial class BillingOperations
{
    public async Task<WalletView?> WalletAsync(long workspace, CancellationToken token)
    {
        if (await MerchantAsync(workspace, token) is not { } member ||
            !(member.Access.Balance || member.Access.History || member.Access.Consume || member.Access.Purchase))
            return null;
        var name = await database.Accounts.Where(row => row.Id == workspace).Select(row => row.DisplayName).SingleAsync(token);
        var trial = await TrialUsageAsync(member.Actor, token);
        var wallet = member.Access.Balance ? Totals(await Wallets.AsNoTracking().SingleOrDefaultAsync(row => row.AccountId == workspace, token)) : null;
        return new(workspace, name, member.Access, wallet, trial);
    }

    private async Task<TrialUsage> TrialUsageAsync(long actor, CancellationToken token)
    {
        var groups = await Trial.Where(row => row.MerchantId == actor).GroupBy(row => new { row.Used, IsImage = row.ImageKey != 0 })
            .Select(group => new { group.Key.Used, group.Key.IsImage, Count = group.Count() }).ToListAsync(token);
        int Count(bool used, bool image) => groups.SingleOrDefault(row => row.Used == used && row.IsImage == image)?.Count ?? 0;
        return new(await EligibleAsync(actor, token), Count(false, false), Count(true, false), Count(false, true), Count(true, true));
    }

    public async Task<BillingPage<CreditEntry>?> HistoryAsync(long workspace, BillingQuery query, CancellationToken token) =>
        await MerchantAsync(workspace, token) is { Access.History: true } ? await HistoryCoreAsync(query with { Workspace = workspace }, token) : null;

    public async Task<BillingPage<CreditEntry>?> HistoryAsync(BillingQuery query, CancellationToken token) =>
        await staff.AllowsAsync(PlatformAccess.ReadCredits, token) ? await HistoryCoreAsync(query, token) : null;

    private async Task<BillingPage<CreditEntry>> HistoryCoreAsync(BillingQuery query, CancellationToken token)
    {
        var ledger = Ledger.AsNoTracking();
        if (query.Workspace is { } workspace) ledger = ledger.Where(row => row.AccountId == workspace);
        if (query.Kind is { } kind) ledger = ledger.Where(row => row.Kind == kind);
        if (Start(query.From) is { } start) ledger = ledger.Where(row => row.AtUtc >= start);
        if (End(query.Through) is { } end) ledger = ledger.Where(row => row.AtUtc < end);
        var rows = from row in ledger
                   join account in database.Accounts on row.AccountId equals account.Id
                   join actor in database.Users on row.ActorId equals actor.Id
                   select new { row, account.DisplayName, Actor = actor.DisplayName, actor.Email };
        if (Clean(query.Search, 160) is { } search)
        {
            if (Guid.TryParse(search, out var reference)) rows = rows.Where(item => item.row.Reference == reference || item.row.Operation == reference);
            else rows = rows.Where(item => item.DisplayName.Contains(search) || item.Actor.Contains(search) ||
                (item.Email != null && item.Email.Contains(search)));
        }
        rows = query.Oldest ? rows.OrderBy(item => item.row.AtUtc).ThenBy(item => item.row.Id) :
            rows.OrderByDescending(item => item.row.AtUtc).ThenByDescending(item => item.row.Id);
        return await PageAsync(rows.Select(item => new CreditEntry(item.row.Reference, item.row.AccountId, item.DisplayName, item.row.Kind,
            item.row.Amount, item.row.Before, item.row.After, item.row.ReservedBefore, item.row.ReservedAfter, item.row.ProjectId,
            item.row.Operation, item.row.ActorId, item.Actor, item.row.AtUtc, item.row.Reason)), query.Page, token);
    }

    public async Task<BillingPage<ConsumptionLine>?> ConsumptionAsync(long workspace, BillingQuery query, CancellationToken token)
    {
        if (await MerchantAsync(workspace, token) is not { Access.History: true }) return null;
        var ledger = Ledger.Where(row => row.AccountId == workspace && row.Kind == CreditKind.Consumption);
        if (Start(query.From) is { } start) ledger = ledger.Where(row => row.AtUtc >= start);
        if (End(query.Through) is { } end) ledger = ledger.Where(row => row.AtUtc < end);
        var projects = database.Set<Project>().Where(row => row.AccountId == workspace);
        if (Clean(query.Search, 160) is { } search) projects = projects.Where(row => row.Name.Contains(search));
        var rows = from entry in ledger
                   join project in projects on entry.ProjectId equals project.Id
                   group entry by new { project.Id, project.Name } into grouped
                   select new { grouped.Key.Id, grouped.Key.Name, Credits = grouped.Sum(entry => entry.Amount) };
        var ordered = query.Oldest ? rows.OrderBy(row => row.Credits).ThenBy(row => row.Id) :
            rows.OrderByDescending(row => row.Credits).ThenBy(row => row.Id);
        return await PageAsync(ordered.Select(row => new ConsumptionLine(row.Id, row.Name, row.Credits)), query.Page, token);
    }

    public async Task<BillingPage<WorkspaceWallet>?> WalletsAsync(BillingQuery query, CancellationToken token)
    {
        if (!await staff.AllowsAsync(PlatformAccess.ReadCredits, token)) return null;
        var rows = from wallet in Wallets.AsNoTracking()
                   join account in database.Accounts on wallet.AccountId equals account.Id
                   select new { wallet, account.DisplayName };
        if (query.Workspace is { } workspace) rows = rows.Where(row => row.wallet.AccountId == workspace);
        if (Clean(query.Search, 160) is { } search)
            rows = rows.Where(row => row.DisplayName.Contains(search) || database.MerchantMemberships.Any(member =>
                member.AccountId == row.wallet.AccountId && database.Users.Any(user => user.Id == member.UserId &&
                    (user.DisplayName.Contains(search) || (user.Email != null && user.Email.Contains(search))))));
        return await PageAsync(rows.OrderBy(row => row.DisplayName).ThenBy(row => row.wallet.AccountId)
            .Select(row => new WorkspaceWallet(row.wallet.AccountId, row.DisplayName,
                new(row.wallet.Available, row.wallet.Reserved, row.wallet.Purchased, row.wallet.Consumed,
                    row.wallet.Promotional, row.wallet.Refunded))), query.Page, token);
    }

    public async Task<BillingPage<PurchaseView>?> PurchasesAsync(long workspace, BillingQuery query, CancellationToken token) =>
        await MerchantAsync(workspace, token) is { } member && (member.Access.History || member.Access.Purchase)
            ? await PurchaseListAsync(query with { Workspace = workspace }, token) : null;

    public async Task<BillingPage<PurchaseView>?> PurchasesAsync(BillingQuery query, CancellationToken token) =>
        await staff.AuthorizedActorAsync([PlatformAccess.ApprovePayments, PlatformAccess.ReadEvidence], token) is not null
            ? await PurchaseListAsync(query, token) : null;

    private sealed class PurchaseJoin
    {
        public required PurchaseRecord Record { get; init; }
        public required string Workspace { get; init; }
        public required string Merchant { get; init; }
        public string? Email { get; init; }
    }
    private IQueryable<PurchaseJoin> PurchaseRows() =>
        from row in Purchases.AsNoTracking()
        join account in database.Accounts on row.AccountId equals account.Id
        join merchant in database.Users on row.MerchantId equals merchant.Id
        select new PurchaseJoin { Record = row, Workspace = account.DisplayName, Merchant = merchant.DisplayName, Email = merchant.Email };

    private async Task<BillingPage<PurchaseView>> PurchaseListAsync(BillingQuery query, CancellationToken token)
    {
        var rows = PurchaseRows();
        if (query.Workspace is { } workspace) rows = rows.Where(row => row.Record.AccountId == workspace);
        if (query.Status is { } status) rows = rows.Where(row => row.Record.Status == status);
        if (Start(query.From) is { } start) rows = rows.Where(row => row.Record.CreatedUtc >= start);
        if (End(query.Through) is { } end) rows = rows.Where(row => row.Record.CreatedUtc < end);
        if (Clean(query.Search, 160) is { } search)
        {
            if (Guid.TryParse(search, out var reference))
                rows = rows.Where(row => row.Record.Reference == reference || row.Record.PaymentReference.Contains(search));
            else rows = rows.Where(row => row.Workspace.Contains(search) || row.Merchant.Contains(search) ||
                (row.Email != null && row.Email.Contains(search)) || row.Record.PaymentReference.Contains(search));
        }
        var result = await PageAsync(query.Oldest ? rows.OrderBy(row => row.Record.CreatedUtc).ThenBy(row => row.Record.Id) :
            rows.OrderByDescending(row => row.Record.CreatedUtc).ThenByDescending(row => row.Record.Id), query.Page, token);
        return new(result.Items.Select(PurchaseDetails).ToArray(), result.Page, result.Pages, result.Total);
    }

    public async Task<PurchaseView?> PurchaseAsync(long id, CancellationToken token)
    {
        if (await staff.AuthorizedActorAsync([PlatformAccess.ApprovePayments, PlatformAccess.ReadEvidence], token, recent: true) is null)
            return null;
        var row = await PurchaseRows().SingleOrDefaultAsync(item => item.Record.Id == id, token);
        return row is null ? null : PurchaseDetails(row);
    }

    private static PurchaseView PurchaseDetails(PurchaseJoin item)
    {
        var row = item.Record;
        return new(row.Id, row.AccountId, item.Workspace, row.MerchantId, item.Merchant, row.Reference,
            new(row.PackageId, Read<PackageInput>(row.PackageSnapshot)), new(row.ChannelId, Read<PaymentChannelInput>(row.ChannelSnapshot)),
            row.PaymentReference, row.Status, row.ReceiptKey is not null, row.CreatedUtc, row.DecidedUtc, row.Reason);
    }

    private static DateTime? Start(DateOnly? value) => value is { Year: >= 1000 } date ? date.ToDateTime(TimeOnly.MinValue) : null;
    private static DateTime? End(DateOnly? value) => value is { Year: >= 1000 } date && date < DateOnly.MaxValue ? date.AddDays(1).ToDateTime(TimeOnly.MinValue) : null;
}
