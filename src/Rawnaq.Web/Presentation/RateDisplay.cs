using Rawnaq.Application.Billing;

namespace Rawnaq.Web.Presentation;

public sealed record RateDisplay(DateTime? EffectiveUtc, string StatusKey, string Tone)
{
    public static RateDisplay From(RateView version, DateTime nowUtc)
    {
        var rate = version.Rate;
        // MariaDB/MySQL datetime values have no Kind. The persisted contract is UTC.
        var effective = DateTime.SpecifyKind(rate.EffectiveUtc, DateTimeKind.Utc);
        if (rate.Credits is null)
        {
            // WalletAndPricing and AiProcessing seeded an inactive v1 for each unpriced service.
            var placeholder = version.Version == 1 && !rate.Active && !rate.Trial &&
                rate.ProviderCost is null && rate.Currency is null && effective == new DateTime(2000, 1, 1);
            return new(placeholder ? null : effective, "Billing.Unconfigured", "quiet");
        }
        if (!rate.Active) return new(effective, "Billing.Inactive", "quiet");
        if (effective > nowUtc) return new(effective, "Billing.Scheduled", "info");
        return new(effective, rate.Credits == 0 ? "Billing.Free" : "Billing.Active", "success");
    }
}
