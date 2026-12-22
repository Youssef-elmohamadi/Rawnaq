using Rawnaq.Application.Billing;
using Rawnaq.Domain.Billing;
using Rawnaq.Web.Presentation;

namespace Rawnaq.UnitTests;

public sealed class RateDisplayTests
{
    private static readonly DateTime Now = new(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
    private static readonly RateInput Seed = new("عنوان", "Title", PriceUnit.Product,
        null, null, null, false, false, new DateTime(2000, 1, 1), 1);

    [Fact]
    public void OnlyTheUnconfiguredSeedHidesItsEffectiveDate()
    {
        foreach (var service in Enum.GetValues<BillingService>())
        {
            var display = RateDisplay.From(new(service, 1, Seed), Now);
            Assert.Null(display.EffectiveUtc);
            Assert.Equal("Billing.Unconfigured", display.StatusKey);
        }
        foreach (var rate in new[] { Seed with { ExpectedVersion = 2 }, Seed with { Trial = true },
            Seed with { ProviderCost = 1, Currency = "USD" }, Seed with { EffectiveUtc = Seed.EffectiveUtc.AddSeconds(1) } })
        {
            var display = RateDisplay.From(new(BillingService.ProductTitle, rate.ExpectedVersion, rate), Now);
            Assert.Equal(rate.EffectiveUtc, display.EffectiveUtc);
            Assert.Equal("Billing.Unconfigured", display.StatusKey);
        }
    }

    [Theory]
    [InlineData(0, true, -1, "Free")]
    [InlineData(0, true, 1, "Scheduled")]
    [InlineData(5, true, 1, "Scheduled")]
    [InlineData(5, true, 0, "Active")]
    [InlineData(5, false, 0, "Inactive")]
    [InlineData(0, false, -1, "Inactive")]
    public void ConfiguredPricesRetainDatesAndUtcSemantics(int credits, bool active, int offset, string status)
    {
        var effective = offset < 0 ? Seed.EffectiveUtc : DateTime.SpecifyKind(Now.AddSeconds(offset), DateTimeKind.Unspecified);
        var rate = Seed with { Credits = credits, Active = active, EffectiveUtc = effective };
        var display = RateDisplay.From(new(BillingService.ProductTitle, 1, rate), Now);
        Assert.Equal("Billing." + status, display.StatusKey);
        Assert.Equal(effective, display.EffectiveUtc);
        Assert.Equal(DateTimeKind.Utc, display.EffectiveUtc?.Kind);
        Assert.Equal(DateTimeKind.Unspecified, rate.EffectiveUtc.Kind);
    }
}
