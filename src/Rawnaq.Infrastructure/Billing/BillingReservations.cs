using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Billing;
using Rawnaq.Domain.Billing;

namespace Rawnaq.Infrastructure.Billing;

internal sealed partial class BillingOperations
{
    public Task<BillingResult> ReserveAsync(long workspace, Guid quote, Guid operation, CancellationToken token) =>
        InTransactionAsync(async () =>
        {
            if (operation == Guid.Empty || quote == Guid.Empty) return new("Billing.Invalid");
            var wallet = await LockedWalletAsync(workspace, token);
            if (wallet is null) return new("Billing.Missing");
            var existing = await Reservations.SingleOrDefaultAsync(row => row.AccountId == workspace && row.Operation == operation, token);
            if (existing is not null) return existing.Quote == quote ? new(Id: existing.Id, Reference: operation) : new("Billing.Conflict");
            var accepted = await Quotes.SingleOrDefaultAsync(row => row.AccountId == workspace && row.Reference == quote, token);
            if (accepted?.AcceptedUtc is null) return new("Billing.QuoteChanged");
            if (await Reservations.AnyAsync(row => row.AccountId == workspace && row.Quote == quote, token)) return new("Billing.Conflict");
            if ((await catalog.ReadAsync(workspace, accepted.ProjectId, token))?.Version != accepted.ProjectVersion)
                return new("Billing.QuoteChanged");
            await LockMerchantAsync(accepted.MerchantId, token);
            if (!await CanConsumeAsync(workspace, accepted.MerchantId, token)) return new("Billing.Forbidden");
            if (wallet.Available < accepted.Required) return new("Billing.Insufficient");

            var snapshot = Read<QuoteSnapshot>(accepted.Snapshot);
            if (snapshot.Trial.Length > 0)
            {
                if (!await EligibleAsync(accepted.MerchantId, token)) return new("Billing.TrialChanged");
                var current = await Trial.Where(row => row.MerchantId == accepted.MerchantId)
                    .Select(row => new { row.ProductId, row.ImageKey }).ToListAsync(token);
                if (snapshot.Trial.Any(target => current.Any(row => row.ProductId == target.Product)) ||
                    current.Count(row => row.ImageKey == 0) + snapshot.Trial.Count(row => row.Image is null) > 3 ||
                    current.Count(row => row.ImageKey != 0) + snapshot.Trial.Count(row => row.Image is not null) > 9)
                    return new("Billing.TrialChanged");
            }

            var reservation = new ReservationRecord { AccountId = workspace, Quote = quote, Operation = operation,
                ExpiresUtc = Now.AddMinutes(30), State = ReservationStatus.Held };
            Reservations.Add(reservation);
            await database.SaveChangesAsync(token);
            foreach (var target in snapshot.Trial)
                Trial.Add(new() { MerchantId = accepted.MerchantId, ProductId = target.Product, ImageKey = target.Image ?? 0,
                    ReservationId = reservation.Id });
            Entry(wallet, CreditKind.Reservation, accepted.Required, $"reserve:{operation:N}", accepted.MerchantId,
                "ProjectReservation", accepted.ProjectId, operation);
            return new(Id: reservation.Id, Reference: operation);
        }, token);

    public async Task<ReservedWork?> ReadAsync(long workspace, Guid operation, CancellationToken token)
    {
        var reservation = await Reservations.AsNoTracking().SingleOrDefaultAsync(row =>
            row.AccountId == workspace && row.Operation == operation, token);
        if (reservation is null) return null;
        var quote = await Quotes.AsNoTracking().SingleAsync(row => row.AccountId == workspace && row.Reference == reservation.Quote, token);
        var snapshot = Read<QuoteSnapshot>(quote.Snapshot);
        return new(reservation.Quote, operation, workspace, quote.ProjectId, quote.Required, snapshot.Trial, reservation.ExpiresUtc,
            reservation.State, snapshot.Selection, snapshot.Lines, snapshot.Enhancements, snapshot.Brand, snapshot.Overrides);
    }

    public Task<BillingResult> StartAsync(long workspace, Guid operation, CancellationToken token) =>
        InTransactionAsync(async () =>
        {
            await LockWorkspaceAsync(workspace, token);
            var reservation = await Reservations.SingleOrDefaultAsync(row => row.AccountId == workspace && row.Operation == operation, token);
            if (reservation is null) return new("Billing.Missing");
            if (reservation.State == ReservationStatus.Started) return new("Billing.AlreadyStarted");
            if (reservation.State != ReservationStatus.Held || reservation.ExpiresUtc <= Now) return new("Billing.Conflict");
            var quote = await Quotes.SingleAsync(row => row.AccountId == workspace && row.Reference == reservation.Quote, token);
            if ((await catalog.ReadAsync(workspace, quote.ProjectId, token))?.Version != quote.ProjectVersion)
                return new("Billing.QuoteChanged");
            if (!await CanConsumeAsync(workspace, quote.MerchantId, token)) return new("Billing.Forbidden");
            reservation.State = ReservationStatus.Started;
            return new(Id: reservation.Id);
        }, token);

    public Task<BillingResult> SettleAsync(long workspace, Guid operation, long successfulCredits, IReadOnlyList<TrialTarget> successfulTrial,
        CancellationToken token) => SettleCoreAsync(workspace, operation, successfulCredits, successfulTrial, false, token);

    private Task<BillingResult> SettleCoreAsync(long workspace, Guid operation, long successfulCredits, IReadOnlyList<TrialTarget> successfulTrial,
        bool reclaim, CancellationToken token) => InTransactionAsync(async () =>
    {
        if (successfulCredits < 0 || successfulTrial.Count > 12 || successfulTrial.Any(row => row.Product <= 0 || row.Image is <= 0))
            return new("Billing.AmountInvalid");
        var wallet = await LockedWalletAsync(workspace, token);
        var reservation = await Reservations.SingleOrDefaultAsync(row => row.AccountId == workspace && row.Operation == operation, token);
        if (wallet is null || reservation is null) return new("Billing.Missing");
        if (reclaim && (reservation.State != ReservationStatus.Held || reservation.ExpiresUtc > Now)) return new("Billing.Conflict");
        var success = successfulTrial.Concat(successfulTrial.Where(row => row.Image.HasValue).Select(row => new TrialTarget(row.Product, null)))
            .Distinct().OrderBy(row => row.Product).ThenBy(row => row.Image).ToArray();
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Json(success))));
        if (reservation.State == ReservationStatus.Settled)
            return reservation.SettledCredits == successfulCredits && reservation.SettlementDigest == digest ? new(Id: reservation.Id) : new("Billing.Conflict");
        if ((successfulCredits > 0 || success.Length > 0) && reservation.State != ReservationStatus.Started) return new("Billing.Conflict");

        var quote = await Quotes.SingleAsync(row => row.AccountId == workspace && row.Reference == reservation.Quote, token);
        if (successfulCredits > quote.Required) return new("Billing.AmountInvalid");
        var reserved = await Trial.Where(row => row.ReservationId == reservation.Id).ToListAsync(token);
        if (success.Any(target => !reserved.Any(row => row.ProductId == target.Product && row.ImageKey == (target.Image ?? 0))))
            return new("Billing.TrialChanged");
        foreach (var target in reserved)
        {
            if (success.Contains(new(target.ProductId, target.ImageKey == 0 ? null : target.ImageKey))) target.Used = true;
            else Trial.Remove(target);
        }
        if (successfulCredits > 0)
            Entry(wallet, CreditKind.Consumption, successfulCredits, $"consume:{operation:N}", quote.MerchantId, "ProjectSettlement",
                quote.ProjectId, operation);
        Entry(wallet, CreditKind.ReservationRelease, quote.Required - successfulCredits, $"release:{operation:N}", quote.MerchantId,
            reclaim ? "ProjectReservationExpired" : "ProjectReservationCompleted", quote.ProjectId, operation);
        if (success.Length > 0)
            Entry(wallet, CreditKind.TrialGrant, 0, $"trial:{operation:N}", quote.MerchantId,
                "ProjectTrialUsage", quote.ProjectId, operation);
        reservation.SettledCredits = successfulCredits;
        reservation.SettlementDigest = digest;
        reservation.State = ReservationStatus.Settled;
        return new(Id: reservation.Id);
    }, token);

    public Task<BillingResult> RefundAsync(long workspace, Guid operation, long credits, string reason, CancellationToken token) =>
        InTransactionAsync(async () =>
        {
            if (credits <= 0) return new("Billing.AmountInvalid");
            if (Clean(reason, 400) is not { } explanation) return new("Billing.ReasonRequired");
            var wallet = await LockedWalletAsync(workspace, token);
            var reservation = await Reservations.SingleOrDefaultAsync(row => row.AccountId == workspace && row.Operation == operation, token);
            if (wallet is null || reservation is null) return new("Billing.Missing");
            if (reservation.State != ReservationStatus.Settled || credits > reservation.SettledCredits) return new("Billing.AmountInvalid");
            var request = $"refund:{operation:N}";
            var previous = await Ledger.SingleOrDefaultAsync(row => row.AccountId == workspace && row.RequestKey == request, token);
            if (previous is not null) return previous.Amount == credits && previous.Reason == explanation
                ? new(Reference: previous.Reference) : new("Billing.Conflict");
            var quote = await Quotes.SingleAsync(row => row.AccountId == workspace && row.Reference == reservation.Quote, token);
            var entry = Entry(wallet, CreditKind.Refund, credits, request, quote.MerchantId, explanation, quote.ProjectId, operation);
            Audit(quote.MerchantId, quote.ProjectId, "Project", "ProcessingCreditsRefunded", "Billing");
            return new(Reference: entry.Reference);
        }, token);

    public async Task<int> ReleaseAbandonedAsync(CancellationToken token)
    {
        var now = Now;
        var rows = await Reservations.AsNoTracking().Where(row => row.State == ReservationStatus.Held && row.ExpiresUtc <= now)
            .OrderBy(row => row.ExpiresUtc).ThenBy(row => row.Id).Take(100).Select(row => new { row.AccountId, row.Operation }).ToListAsync(token);
        var released = 0;
        foreach (var row in rows)
            if ((await SettleCoreAsync(row.AccountId, row.Operation, 0, [], true, token)).Succeeded) released++;
        return released;
    }
}
