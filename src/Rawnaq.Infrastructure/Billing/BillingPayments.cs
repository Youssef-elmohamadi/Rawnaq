using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Billing;
using Rawnaq.Domain.Billing;
using Rawnaq.Infrastructure.Projects;

namespace Rawnaq.Infrastructure.Billing;

internal sealed partial class BillingOperations
{
    public async Task<BillingResult> RequestAsync(long workspace, PurchaseInput input, ReceiptInput? receipt, CancellationToken token)
    {
        if (await MerchantAsync(workspace, token) is not { Access.Purchase: true } member) return new("Billing.Forbidden");
        if (input.Request == Guid.Empty) return new("Billing.Conflict");
        if (Clean(input.PaymentReference, 100) is not { } reference || NormalizeReference(reference) is not { Length: > 0 } normalized)
            return new("Billing.ReferenceInvalid", Field: "PaymentReference");
        if (await Purchases.AsNoTracking().SingleOrDefaultAsync(row => row.AccountId == workspace && row.Reference == input.Request, token)
            is { } previous) return ReplayPurchase(previous, member.Actor, input, normalized);
        string? key = null;
        string? type = null;
        if (receipt is not null)
        {
            try
            {
                if (!ImportFiles.IsImage(receipt.Name)) return new("Billing.ReceiptInvalid", Field: "Receipt");
                await using var spool = ImportFiles.Temporary();
                await ImportFiles.CopyAsync(receipt.Content, spool, 8 * 1024 * 1024, token);
                (type, _) = ImportFiles.ReadImage(spool, new(configuration));
                key = "receipt-" + Guid.NewGuid().ToString("N");
                spool.Position = 0;
                await storage.PutAsync(key, spool, token);
            }
            catch (Exception error) when (error is IntakeException or InvalidDataException or IOException or UnauthorizedAccessException)
            {
                return new(error is IntakeException or InvalidDataException ? "Billing.ReceiptInvalid" : "Billing.ReceiptUnavailable", Field: "Receipt");
            }
        }

        var attached = false;
        var result = await InTransactionAsync(async () =>
        {
            var wallet = await LockedWalletAsync(workspace, token);
            if (wallet is null || await MerchantAsync(workspace, token) is not { Access.Purchase: true } actor)
                return new("Billing.Forbidden");
            var existing = await Purchases.SingleOrDefaultAsync(row => row.AccountId == workspace && row.Reference == input.Request, token);
            if (existing is not null) return ReplayPurchase(existing, actor.Actor, input, normalized);
            var package = await AvailablePackages(Now).SingleOrDefaultAsync(row => row.Id == input.Package && row.Version == input.PackageVersion, token);
            if (package is null) return new("Billing.PackageUnavailable", Field: "Package");
            var channel = await Channels.SingleOrDefaultAsync(row => row.Id == input.Channel && row.Active && row.Version == input.ChannelVersion, token);
            if (channel is null) return new("Billing.ChannelUnavailable", Field: "Channel");
            if (await Purchases.AnyAsync(row => row.ChannelId == channel.Id && row.ApprovedReference == normalized, token))
                return new("Billing.ReferenceUsed", Field: "PaymentReference");
            if (await Purchases.AnyAsync(row => row.AccountId == workspace && row.ChannelId == channel.Id &&
                    row.NormalizedReference == normalized && row.Status == PurchaseStatus.Pending, token))
                return new("Billing.ReferencePending", Field: "PaymentReference");
            var request = new PurchaseRecord
            {
                AccountId = workspace, MerchantId = actor.Actor, PackageId = package.Id, ChannelId = channel.Id,
                PackageSnapshot = package.Settings, ChannelSnapshot = channel.Settings, Currency = package.Currency,
                AmountDue = package.Price, CreditUnits = checked(package.Credits + package.Bonus),
                Reference = input.Request, PaymentReference = reference, NormalizedReference = normalized, Status = PurchaseStatus.Pending,
                ReceiptKey = key, ReceiptType = type, CreatedUtc = Now
            };
            Purchases.Add(request);
            await database.SaveChangesAsync(token);
            attached = true;
            Audit(actor.Actor, request.Id, "CreditPurchase", "PurchaseRequested", "Billing");
            return new(Id: request.Id, Reference: request.Reference);
        }, token);
        if (key is not null && (!attached || !result.Succeeded))
            await storage.DeleteAsync(key, token);
        return result;
    }

    private static BillingResult ReplayPurchase(PurchaseRecord record, long actor, PurchaseInput input, string normalized) =>
        record.MerchantId == actor && record.PackageId == input.Package && record.ChannelId == input.Channel &&
        record.NormalizedReference == normalized && Read<PackageInput>(record.PackageSnapshot).Version == input.PackageVersion &&
        Read<PaymentChannelInput>(record.ChannelSnapshot).Version == input.ChannelVersion
            ? new(Id: record.Id, Reference: record.Reference) : new("Billing.Conflict");

    private static string? NormalizeReference(string value)
    {
        var normalized = value.Normalize(System.Text.NormalizationForm.FormKC).ToUpperInvariant().Replace(" ", "");
        return normalized.Length <= 100 && normalized.All(c => char.IsLetterOrDigit(c) || c is '-' or '.' or '_' or '/' or ':')
            ? normalized : null;
    }

    public Task<BillingResult> CancelAsync(long workspace, long purchase, CancellationToken token) =>
        InTransactionAsync(async () =>
        {
            await LockWorkspaceAsync(workspace, token);
            if (await MerchantAsync(workspace, token) is not { Access.Purchase: true } member) return new("Billing.Forbidden");
            var row = await Purchases.SingleOrDefaultAsync(item => item.AccountId == workspace && item.Id == purchase, token);
            if (row is null || row.MerchantId != member.Actor) return new("Billing.Missing");
            if (row.Status == PurchaseStatus.Cancelled) return new(Id: row.Id);
            if (row.Status != PurchaseStatus.Pending) return new("Billing.Conflict");
            row.Status = PurchaseStatus.Cancelled;
            row.DecidedUtc = Now;
            row.DecidedBy = member.Actor;
            Audit(member.Actor, row.Id, "CreditPurchase", "PurchaseCancelled", "Billing");
            return new(Id: row.Id);
        }, token);

    public Task<BillingResult> DecideAsync(long id, bool approve, string? reason, CancellationToken token) =>
        InTransactionAsync(async () =>
        {
            if (Clean(reason, 400) is not { } explanation) return new("Billing.ReasonRequired", Field: "Reason");
            var actor = await FinanceWriteAsync(PlatformAccess.ApprovePayments, token);
            if (actor is null) return new("Billing.Reverify");
            var row = await Purchases.SingleOrDefaultAsync(value => value.Id == id, token);
            if (row is null) return new("Billing.Missing");
            var wallet = await LockedWalletAsync(row.AccountId, token);
            if (wallet is null) return new("Billing.Missing");
            await database.Entry(row).ReloadAsync(token);
            if (approve && row.Status == PurchaseStatus.Approved || !approve && row.Status == PurchaseStatus.Rejected)
                return new(Id: row.Id, Reference: row.Reference);
            if (row.Status != PurchaseStatus.Pending) return new("Billing.Conflict");
            if (approve)
            {
                if (await database.IsTenantDeletionOpenAsync(row.AccountId, token)) return new("Billing.Conflict");
                var reference = row.NormalizedReference;
                if (await Purchases.AnyAsync(other => other.ChannelId == row.ChannelId && other.ApprovedReference == reference, token))
                    return new("Billing.ReferenceUsed");
                row.ApprovedReference = reference;
                var package = Read<PackageInput>(row.PackageSnapshot);
                Entry(wallet, CreditKind.Purchase, package.Credits, $"purchase:{row.Id}", actor.Value, explanation, operation: row.Reference);
                if (package.Bonus > 0)
                    Entry(wallet, CreditKind.PromotionalGrant, package.Bonus, $"bonus:{row.Id}", actor.Value, explanation, operation: row.Reference);
            }
            row.Status = approve ? PurchaseStatus.Approved : PurchaseStatus.Rejected;
            row.DecidedBy = actor.Value;
            row.DecidedUtc = Now;
            row.Reason = explanation;
            Audit(actor.Value, row.Id, "CreditPurchase", approve ? "PurchaseApproved" : "PurchaseRejected", "Billing");
            return new(Id: row.Id, Reference: row.Reference);
        }, token);

    public Task<BillingResult> AdjustAsync(long workspace, CreditKind kind, long credits, string? reason, Guid request, CancellationToken token) =>
        InTransactionAsync(async () =>
        {
            if (kind is not (CreditKind.ManualTopUp or CreditKind.AdministrativeAdjustment or CreditKind.PromotionalGrant) ||
                credits == 0 || credits is < -AmountLimit or > AmountLimit || credits < 0 && kind != CreditKind.AdministrativeAdjustment)
                return new("Billing.AmountInvalid", Field: "Credits");
            if (Clean(reason, 400) is not { } explanation) return new("Billing.ReasonRequired", Field: "Reason");
            if (request == Guid.Empty) return new("Billing.Conflict");
            var actor = await FinanceWriteAsync(PlatformAccess.AdjustCredits, token);
            if (actor is null) return new("Billing.Reverify");
            var wallet = await LockedWalletAsync(workspace, token);
            if (wallet is null) return new("Billing.Missing");
            var key = $"adjust:{request:N}";
            var prior = await Ledger.SingleOrDefaultAsync(row => row.AccountId == workspace && row.RequestKey == key, token);
            if (prior is not null) return prior.ActorId == actor.Value && prior.Amount == credits && prior.Kind == kind && prior.Reason == explanation
                ? new(Reference: prior.Reference) : new("Billing.Conflict");
            if (credits < 0 && wallet.Available < -credits) return new("Billing.Insufficient", Field: "Credits");
            var entry = Entry(wallet, kind, credits, key, actor.Value, explanation, operation: request);
            Audit(actor.Value, workspace, "CreditWallet", kind.ToString(), "Billing");
            return new(Reference: entry.Reference);
        }, token);

    public async Task<PaymentReceipt?> ReceiptAsync(long workspace, long purchase, CancellationToken token)
    {
        if (await MerchantAsync(workspace, token) is not { } member || !(member.Access.Purchase || member.Access.History)) return null;
        var row = await Purchases.AsNoTracking().SingleOrDefaultAsync(value => value.Id == purchase && value.AccountId == workspace, token);
        return await OpenReceiptAsync(row, token);
    }

    public async Task<PaymentReceipt?> ReceiptAsync(long id, CancellationToken token)
    {
        var actor = await staff.AuthorizedActorAsync([PlatformAccess.ReadEvidence], token, recent: true);
        if (actor is null) return null;
        var row = await Purchases.AsNoTracking().SingleOrDefaultAsync(value => value.Id == id, token);
        if (row?.ReceiptKey is null) return null;
        Audit(actor.Value, id, "CreditPurchase", "PaymentReceiptAccessed", "Billing");
        await database.SaveChangesAsync(token);
        return await OpenReceiptAsync(row, token);
    }

    private async Task<PaymentReceipt?> OpenReceiptAsync(PurchaseRecord? row, CancellationToken token)
    {
        if (row?.ReceiptKey is not { } key || row.ReceiptType is not { } type) return null;
        var stream = await storage.OpenAsync(key, token);
        return stream is null ? null : new(stream, type, type switch
        {
            "image/jpeg" => "receipt.jpg",
            "image/png" => "receipt.png",
            _ => "receipt.webp"
        });
    }
}
