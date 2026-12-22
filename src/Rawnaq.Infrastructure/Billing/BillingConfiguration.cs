using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Billing;
using Rawnaq.Domain.Billing;

namespace Rawnaq.Infrastructure.Billing;

internal sealed partial class BillingOperations
{
    private DbSet<PackageRecord> Packages => database.Set<PackageRecord>();
    private DbSet<ChannelRecord> Channels => database.Set<ChannelRecord>();

    private IQueryable<PackageRecord> AvailablePackages(DateTime now) => Packages.Where(row => row.Active &&
        (row.StartsUtc == null || row.StartsUtc <= now) && (row.EndsUtc == null || row.EndsUtc > now));

    public async Task<IReadOnlyList<CreditPackage>> PackagesAsync(long workspace, CancellationToken token) =>
        await MerchantAsync(workspace, token) is { Access.Purchase: true }
        ? (await AvailablePackages(Now).AsNoTracking().OrderBy(row => row.Position).ThenBy(row => row.Id).Take(100)
            .ToListAsync(token)).Select(row => new CreditPackage(row.Id, Read<PackageInput>(row.Settings))).ToArray() : [];

    public async Task<IReadOnlyList<CreditPackage>?> PackagesAsync(CancellationToken token) =>
        await staff.AuthorizedActorAsync([PlatformAccess.ReadPackages, PlatformAccess.WritePackages], token) is not null
        ? (await Packages.AsNoTracking().OrderBy(row => row.Position).ThenBy(row => row.Id).Take(100)
            .ToListAsync(token)).Select(row => new CreditPackage(row.Id, Read<PackageInput>(row.Settings))).ToArray() : null;

    public async Task<IReadOnlyList<PaymentChannel>> ChannelsAsync(long workspace, CancellationToken token) =>
        await MerchantAsync(workspace, token) is { Access.Purchase: true }
        ? (await Channels.AsNoTracking().Where(row => row.Active).OrderBy(row => row.Id).Take(40)
            .ToListAsync(token)).Select(row => new PaymentChannel(row.Id, Read<PaymentChannelInput>(row.Settings))).ToArray() : [];

    public async Task<IReadOnlyList<PaymentChannel>?> ChannelsAsync(CancellationToken token) =>
        await staff.AllowsAsync(PlatformAccess.WriteChannels, token)
        ? (await Channels.AsNoTracking().OrderBy(row => row.Id).Take(40)
            .ToListAsync(token)).Select(row => new PaymentChannel(row.Id, Read<PaymentChannelInput>(row.Settings))).ToArray() : null;

    public async Task<BillingResult> SavePackageAsync(long? id, PackageInput input, CancellationToken token)
    {
        if (Clean(input.ArabicName, 120) is not { } arabic) return new("Billing.Invalid", Field: "ArabicName");
        if (Clean(input.EnglishName, 120) is not { } english) return new("Billing.Invalid", Field: "EnglishName");
        if (!string.IsNullOrWhiteSpace(input.ArabicDescription) && Multiline(input.ArabicDescription, 1000) is null)
            return new("Billing.Invalid", Field: "ArabicDescription");
        if (!string.IsNullOrWhiteSpace(input.EnglishDescription) && Multiline(input.EnglishDescription, 1000) is null)
            return new("Billing.Invalid", Field: "EnglishDescription");
        if (input.Credits is <= 0 or > AmountLimit) return new("Billing.AmountInvalid", Field: "Credits");
        if (input.Bonus is < 0 or > AmountLimit) return new("Billing.AmountInvalid", Field: "Bonus");
        if (!Money(input.Price) || input.Price <= 0) return new("Billing.AmountInvalid", Field: "Price");
        if (Currency(input.Currency) is not { } currency) return new("Billing.CurrencyInvalid", Field: "Currency");
        if (input.Order is < 0 or > 10000) return new("Billing.Invalid", Field: "Order");
        if (input.StartsUtc is { Year: < 1000 } || input.EndsUtc is { Year: < 1000 } || input.StartsUtc >= input.EndsUtc)
            return new("Billing.DateInvalid", Field: "EndsUtc");
        return await InTransactionAsync(async () =>
        {
            var actor = await FinanceWriteAsync(PlatformAccess.WritePackages, token);
            if (actor is null) return new("Billing.Reverify");
            var package = id is null ? null : await Packages.FindAsync([id.Value], token);
            if (id.HasValue && (package is null || package.Version != input.Version)) return new("Billing.Conflict");
            if (package is null)
            {
                if (await Packages.CountAsync(token) >= 100) return new("Billing.Limit");
                package = new();
                Packages.Add(package);
            }
            package.Version = Guid.NewGuid();
            package.Active = input.Active;
            package.Featured = input.Featured;
            package.Position = input.Order;
            package.StartsUtc = input.StartsUtc;
            package.EndsUtc = input.EndsUtc;
            package.Credits = input.Credits;
            package.Bonus = input.Bonus;
            package.Price = input.Price;
            package.Currency = currency;
            package.Settings = Json(input with { ArabicName = arabic, EnglishName = english, Currency = currency, Version = package.Version,
                ArabicDescription = Multiline(input.ArabicDescription, 1000), EnglishDescription = Multiline(input.EnglishDescription, 1000) });
            await database.SaveChangesAsync(token);
            Audit(actor.Value, package.Id, "CreditPackage", "PackageSaved", "Billing");
            return new(Id: package.Id);
        }, token);
    }

    public async Task<BillingResult> SaveChannelAsync(long? id, PaymentChannelInput input, CancellationToken token)
    {
        if (Clean(input.ArabicName, 120) is not { } arabic) return new("Billing.Invalid", Field: "ArabicName");
        if (Clean(input.EnglishName, 120) is not { } english) return new("Billing.Invalid", Field: "EnglishName");
        if (Multiline(input.ArabicInstructions, 4000) is not { } arInstructions) return new("Billing.Invalid", Field: "ArabicInstructions");
        if (Multiline(input.EnglishInstructions, 4000) is not { } enInstructions) return new("Billing.Invalid", Field: "EnglishInstructions");
        return await InTransactionAsync(async () =>
        {
            var actor = await FinanceWriteAsync(PlatformAccess.WriteChannels, token);
            if (actor is null) return new("Billing.Reverify");
            var channel = id is null ? null : await Channels.FindAsync([id.Value], token);
            if (id.HasValue && (channel is null || channel.Version != input.Version)) return new("Billing.Conflict");
            if (channel is null)
            {
                if (await Channels.CountAsync(token) >= 40) return new("Billing.Limit");
                channel = new();
                Channels.Add(channel);
            }
            channel.Active = input.Active;
            channel.Version = Guid.NewGuid();
            channel.Settings = Json(input with { ArabicName = arabic, EnglishName = english, ArabicInstructions = arInstructions,
                EnglishInstructions = enInstructions, Version = channel.Version });
            await database.SaveChangesAsync(token);
            Audit(actor.Value, channel.Id, "PaymentChannel", "PaymentChannelSaved", "Billing");
            return new(Id: channel.Id);
        }, token);
    }

    public async Task<BillingPage<RateView>?> RatesAsync(BillingService? service, int page, CancellationToken token)
    {
        if (await staff.AuthorizedActorAsync([PlatformAccess.ReadRates, PlatformAccess.WriteRates], token) is null) return null;
        var rates = Rates.AsNoTracking();
        if (service is { } selected)
            rates = rates.Where(row => row.Service == selected);
        else rates = rates.Where(row => row.Version == Rates.Where(other => other.Service == row.Service).Max(other => other.Version));
        var items = await PageAsync(rates.OrderBy(row => row.Service).ThenByDescending(row => row.Version), page, token);
        return new(items.Items.Select(row => new RateView(row.Service, row.Version, new(row.ArabicName, row.EnglishName, row.Unit,
            row.Credits, row.ProviderCost, row.Currency, row.Active, row.Trial, row.EffectiveUtc, row.Version))).ToArray(),
            items.Page, items.Pages, items.Total);
    }

    public async Task<BillingResult> SaveRateAsync(BillingService service, RateInput input, CancellationToken token)
    {
        if (!Enum.IsDefined(service) || !Enum.IsDefined(input.Unit)) return new("Billing.Invalid", Field: "Unit");
        if (Clean(input.ArabicName, 120) is not { } arabic) return new("Billing.Invalid", Field: "ArabicName");
        if (Clean(input.EnglishName, 120) is not { } english) return new("Billing.Invalid", Field: "EnglishName");
        if (input.Credits is < 0 or > AmountLimit || input.Active && input.Credits is null)
            return new("Billing.AmountInvalid", Field: "Credits");
        if (input.ProviderCost is { } cost && !Money(cost)) return new("Billing.AmountInvalid", Field: "ProviderCost");
        var currency = Currency(input.Currency);
        if ((input.ProviderCost.HasValue || input.Active || !string.IsNullOrWhiteSpace(input.Currency)) && currency is null)
            return new("Billing.CurrencyInvalid", Field: "Currency");
        if (input.EffectiveUtc.Year < 1000) return new("Billing.DateInvalid", Field: "EffectiveUtc");
        return await InTransactionAsync(async () =>
        {
            var actor = await FinanceWriteAsync(PlatformAccess.WriteRates, token);
            if (actor is null) return new("Billing.Reverify");
            var version = await Rates.Where(row => row.Service == service).MaxAsync(row => (int?)row.Version, token) ?? 0;
            if (version != input.ExpectedVersion) return new("Billing.Conflict");
            Rates.Add(new() { Service = service, Version = checked(version + 1), ArabicName = arabic, EnglishName = english, Unit = input.Unit,
                Credits = input.Credits, ProviderCost = input.ProviderCost, Currency = currency, Active = input.Active, Trial = input.Trial,
                EffectiveUtc = input.EffectiveUtc });
            Audit(actor.Value, (int)service, "ServicePrice", "PriceVersionAdded", "Billing");
            return new();
        }, token);
    }

    private async Task<long?> FinanceWriteAsync(string permission, CancellationToken token)
    {
        await staff.LockGuardAsync(token);
        return await staff.AuthorizedActorAsync([permission], token, recent: true);
    }
}
