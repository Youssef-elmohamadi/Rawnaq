namespace Rawnaq.Domain.Billing;

public enum CreditKind { Purchase = 1, ManualTopUp, PromotionalGrant, TrialGrant, Reservation, Consumption, ReservationRelease, Refund, AdministrativeAdjustment }
public enum PriceUnit { Product = 1, Image, Output, Language, Operation }
public enum PurchaseStatus { Pending = 1, Approved, Rejected, Cancelled }
public enum ReservationStatus { Held = 1, Started, Settled }
public enum BillingService
{
    BackgroundRemoval = 1, ImageEnhancement, LightingCorrection, BackgroundGeneration, ImageResize,
    DimensionOverlay, ImageVariation, ProductTitle, ShortDescription, LongDescription,
    SeoTitle, SeoDescription, Keywords, Translation, BilingualContent, ProductAttributes
}

public sealed class CreditWallet
{
    private CreditWallet() { }
    public CreditWallet(long accountId) => AccountId = accountId;

    public long AccountId { get; private set; }
    public long Available { get; private set; }
    public long Reserved { get; private set; }
    public long Purchased { get; private set; }
    public long Consumed { get; private set; }
    public long Promotional { get; private set; }
    public long Refunded { get; private set; }

    public void Apply(CreditKind kind, long amount)
    {
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        if (amount < 0 && kind != CreditKind.AdministrativeAdjustment)
            throw new ArgumentOutOfRangeException(nameof(amount));
        checked
        {
            var available = Available;
            var reserved = Reserved;
            switch (kind)
            {
                case CreditKind.Reservation: available -= amount; reserved += amount; break;
                case CreditKind.Consumption: reserved -= amount; break;
                case CreditKind.ReservationRelease: reserved -= amount; available += amount; break;
                case CreditKind.TrialGrant: break;
                default: available += amount; break;
            }
            if (available < 0 || reserved < 0) throw new InvalidOperationException("Insufficient credits.");
            switch (kind)
            {
                case CreditKind.Purchase: Purchased += amount; break;
                case CreditKind.Consumption: Consumed += amount; break;
                case CreditKind.PromotionalGrant: Promotional += amount; break;
                case CreditKind.Refund: Refunded += amount; break;
            }
            Available = available;
            Reserved = reserved;
        }
    }
}
