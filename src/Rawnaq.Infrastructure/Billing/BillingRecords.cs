using Rawnaq.Domain.Billing;

namespace Rawnaq.Infrastructure.Billing;

internal sealed class CreditLedger
{
    public long Id { get; set; }
    public Guid Reference { get; set; }
    public long AccountId { get; set; }
    public CreditKind Kind { get; set; }
    public long Amount { get; set; }
    public long Before { get; set; }
    public long After { get; set; }
    public long ReservedBefore { get; set; }
    public long ReservedAfter { get; set; }
    public long? ProjectId { get; set; }
    public Guid? Operation { get; set; }
    public long ActorId { get; set; }
    public DateTime AtUtc { get; set; }
    public string Reason { get; set; } = "";
    public string RequestKey { get; set; } = "";
}
internal sealed class ServicePrice
{
    public BillingService Service { get; set; }
    public int Version { get; set; }
    public string ArabicName { get; set; } = "";
    public string EnglishName { get; set; } = "";
    public PriceUnit Unit { get; set; }
    public long? Credits { get; set; }
    public decimal? ProviderCost { get; set; }
    public string? Currency { get; set; }
    public bool Active { get; set; }
    public bool Trial { get; set; }
    public DateTime EffectiveUtc { get; set; }
}
internal sealed class PackageRecord
{
    public long Id { get; set; }
    public Guid Version { get; set; }
    public bool Active { get; set; }
    public bool Featured { get; set; }
    public int Position { get; set; }
    public DateTime? StartsUtc { get; set; }
    public DateTime? EndsUtc { get; set; }
    public long Credits { get; set; }
    public long Bonus { get; set; }
    public decimal Price { get; set; }
    public string Currency { get; set; } = "";
    public string Settings { get; set; } = "";
}
internal sealed class ChannelRecord
{
    public long Id { get; set; }
    public Guid Version { get; set; }
    public bool Active { get; set; }
    public string Settings { get; set; } = "";
}
internal sealed class PurchaseRecord
{
    public long Id { get; set; }
    public long AccountId { get; set; }
    public long MerchantId { get; set; }
    public long PackageId { get; set; }
    public long ChannelId { get; set; }
    public Guid Reference { get; set; }
    public string PackageSnapshot { get; set; } = "";
    public string ChannelSnapshot { get; set; } = "";
    public decimal AmountDue { get; set; }
    public string Currency { get; set; } = "";
    public long CreditUnits { get; set; }
    public string PaymentReference { get; set; } = "";
    public string NormalizedReference { get; set; } = "";
    public string? ApprovedReference { get; set; }
    public PurchaseStatus Status { get; set; }
    public string? ReceiptKey { get; set; }
    public string? ReceiptType { get; set; }
    public DateTime CreatedUtc { get; set; }
    public long? DecidedBy { get; set; }
    public DateTime? DecidedUtc { get; set; }
    public string? Reason { get; set; }
}
internal sealed class QuoteRecord
{
    public Guid Reference { get; set; }
    public long AccountId { get; set; }
    public long ProjectId { get; set; }
    public long MerchantId { get; set; }
    public Guid ProjectVersion { get; set; }
    public DateTime ExpiresUtc { get; set; }
    public DateTime? AcceptedUtc { get; set; }
    public string Snapshot { get; set; } = "";
    public long Required { get; set; }
}
internal sealed class ReservationRecord
{
    public long Id { get; set; }
    public long AccountId { get; set; }
    public Guid Quote { get; set; }
    public Guid Operation { get; set; }
    public DateTime ExpiresUtc { get; set; }
    public ReservationStatus State { get; set; }
    public long SettledCredits { get; set; }
    public string? SettlementDigest { get; set; }
}
internal sealed class TrialUse
{
    public long MerchantId { get; set; }
    public long ProductId { get; set; }
    public long ImageKey { get; set; }
    public long ReservationId { get; set; }
    public bool Used { get; set; }
}
