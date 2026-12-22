using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Billing;
using Rawnaq.Domain.Billing;
using Rawnaq.Domain.Projects;
using Rawnaq.Domain.Stores;

namespace Rawnaq.Infrastructure.Billing;

internal sealed partial class BillingOperations
{
    private IQueryable<ServicePrice> CurrentPrices(DateTime now)
    {
        var current = Rates.AsNoTracking().Where(rate => rate.EffectiveUtc <= now);
        return current.Where(rate => !current.Any(other => other.Service == rate.Service &&
            (other.EffectiveUtc > rate.EffectiveUtc || other.EffectiveUtc == rate.EffectiveUtc && other.Version > rate.Version)));
    }

    public Task<Dictionary<BillingService, bool>> ConfiguredAsync(CancellationToken token) =>
        CurrentPrices(Now).Where(rate => rate.Active && rate.Credits != null)
            .ToDictionaryAsync(rate => rate.Service, rate => rate.Trial && rate.Credits > 0, token);

    private sealed record QuoteSnapshot(QuoteRequest Selection, QuoteLine[] Lines, TrialTarget[] Trial,
        Enhancement Enhancements, StoreProfile Brand, StoreProfile Overrides);

    public async Task<QuoteResult> EstimateAsync(long workspace, long project, QuoteRequest input, CancellationToken token)
    {
        if (await MerchantAsync(workspace, token) is not { Access.Consume: true }) return new("Billing.Forbidden");
        if (input.Products.Count > 500 || input.Products.Any(id => id <= 0) || input.Variations is < 1 or > 10 ||
            input.Services.Count > Enum.GetValues<BillingService>().Length || input.Services.Any(service => !Enum.IsDefined(service)))
            return new("Billing.SelectionInvalid");
        QuoteView? view = null;
        IReadOnlyList<BillingService>? missing = null;
        var result = await InTransactionAsync(async () =>
        {
            var wallet = await LockedWalletAsync(workspace, token);
            if (wallet is null || await MerchantAsync(workspace, token) is not { Access.Consume: true } member)
                return new("Billing.Forbidden");
            var previousTrial = await Trial.Where(row => row.MerchantId == member.Actor)
                .Select(row => new { row.ProductId, row.ImageKey }).ToListAsync(token);
            var excluded = previousTrial.Where(row => row.ImageKey == 0).Select(row => row.ProductId).ToArray();
            var trialCapacity = input.UseTrial && await EligibleAsync(member.Actor, token) ? Math.Max(0, 3 - excluded.Length) : 0;
            var selected = input.Products.Distinct().Order().ToArray();
            var measured = await catalog.MeasureAsync(workspace, project, selected, excluded, trialCapacity, token);
            if (measured is null) return new("Billing.ProjectUnavailable");

            var services = input.Services.Count == 0 ? Defaults(measured.Project.Enhancements) : input.Services.Distinct().Order().ToArray();
            var images = services.Any(IsImage);
            var content = services.Any(service => !IsImage(service));
            var languages = (input.Arabic ? 1 : 0) + (input.English ? 1 : 0);
            if (services.Length == 0 || images && measured.Images == 0 || content && languages == 0 ||
                services.Contains(BillingService.BilingualContent) && languages != 2)
                return new("Billing.SelectionInvalid");

            var now = Now;
            var latest = await CurrentPrices(now).Where(rate => services.Contains(rate.Service))
                .ToDictionaryAsync(rate => rate.Service, token);
            missing = services.Where(service => !latest.TryGetValue(service, out var rate) || !rate.Active || rate.Credits is null).ToArray();
            if (missing.Count > 0) return new("Billing.MissingPrice");
            if (latest.Values.Any(rate => rate.Unit == PriceUnit.Language) && languages == 0 ||
                latest.Values.Any(rate => rate.Unit == PriceUnit.Image) && measured.Images == 0)
                return new("Billing.SelectionInvalid");

            var imageCapacity = 9 - previousTrial.Count(row => row.ImageKey != 0);
            var trialImages = measured.TrialCandidates.SelectMany(row => row.Images.Select(image => (row.Product, Image: image)))
                .Take(Math.Max(0, imageCapacity)).ToLookup(row => row.Product, row => row.Image);
            var trial = new HashSet<TrialTarget>();
            var lines = new List<QuoteLine>(services.Length);
            foreach (var service in services)
            {
                var rate = latest[service];
                var imageService = IsImage(service);
                var usesImagesForTrial = imageService || rate.Unit == PriceUnit.Image;
                var variations = service == BillingService.ImageVariation ? input.Variations : 1;
                var quantity = Quantity(rate.Unit, imageService, measured.Products, measured.Images, Math.Max(1, languages), variations);
                var covered = 0L;
                if (rate.Trial && rate.Credits > 0 && variations == 1)
                {
                    var candidates = measured.TrialCandidates.Where(product => !usesImagesForTrial || trialImages.Contains(product.Product));
                    if (imageService && rate.Unit == PriceUnit.Product)
                        candidates = candidates.Where(product => trialImages[product.Product].Count() == product.TotalImages);
                    var products = candidates.ToArray();
                    var imageCount = products.Sum(product => trialImages[product.Product].Count());
                    var allCovered = products.Length == measured.Products && (!imageService || imageCount == measured.Images);
                    if (products.Length > 0 && (rate.Unit != PriceUnit.Operation || allCovered))
                    {
                        covered = Quantity(rate.Unit, imageService, products.Length, imageCount, Math.Max(1, languages), 1);
                        foreach (var product in products)
                        {
                            trial.Add(new(product.Product, null));
                            if (usesImagesForTrial)
                                foreach (var image in trialImages[product.Product]) trial.Add(new(product.Product, image));
                        }
                    }
                }
                var cost = rate.Credits!.Value;
                lines.Add(new(service, rate.ArabicName, rate.EnglishName, rate.Version, rate.Unit, quantity, cost,
                    checked(quantity * cost), checked(covered * cost)));
            }
            var snapshot = new QuoteSnapshot(input with { Products = selected, Services = services }, lines.ToArray(),
                trial.OrderBy(row => row.Product).ThenBy(row => row.Image).ToArray(), measured.Project.Enhancements,
                measured.Project.Brand, measured.Project.Overrides);
            var quote = new QuoteRecord { Reference = Guid.NewGuid(), AccountId = workspace, ProjectId = project, MerchantId = member.Actor,
                ProjectVersion = measured.Project.Version, ExpiresUtc = now.AddMinutes(30), Snapshot = Json(snapshot),
                Required = lines.Sum(line => line.Subtotal - line.TrialDeduction) };
            Quotes.Add(quote);
            view = Quote(quote, snapshot, member.Access.Balance ? wallet.Available : null);
            return new(Reference: quote.Reference);
        }, token);
        return new(result.Error, view, missing);
    }

    public async Task<QuoteResult> ReadQuoteAsync(long workspace, long project, Guid quote, CancellationToken token)
    {
        if (await MerchantAsync(workspace, token) is not { Access.Consume: true } member) return new("Billing.Forbidden");
        var row = await Quotes.AsNoTracking().SingleOrDefaultAsync(value => value.AccountId == workspace && value.ProjectId == project &&
            value.Reference == quote && value.MerchantId == member.Actor, token);
        if (row is null) return new("Billing.Missing");
        var snapshot = Read<QuoteSnapshot>(row.Snapshot);
        var available = member.Access.Balance ? await Wallets.Where(value => value.AccountId == workspace)
            .Select(value => (long?)value.Available).SingleOrDefaultAsync(token) ?? 0 : (long?)null;
        var error = row.AcceptedUtc is null && row.ExpiresUtc <= Now ? "Billing.QuoteExpired" : null;
        if (row.AcceptedUtc is null && (await catalog.ReadAsync(workspace, project, token))?.Version != row.ProjectVersion)
            error = "Billing.QuoteChanged";
        return new(error, Quote(row, snapshot, available));
    }

    public Task<BillingResult> AcceptAsync(long workspace, long project, Guid quote, CancellationToken token) =>
        InTransactionAsync(async () =>
        {
            await LockWorkspaceAsync(workspace, token);
            if (await MerchantAsync(workspace, token) is not { Access.Consume: true } member) return new("Billing.Forbidden");
            var row = await Quotes.SingleOrDefaultAsync(value => value.AccountId == workspace && value.ProjectId == project &&
                value.Reference == quote && value.MerchantId == member.Actor, token);
            if (row is null) return new("Billing.Missing");
            if (row.AcceptedUtc.HasValue) return new(Reference: quote);
            if (row.ExpiresUtc <= Now) return new("Billing.QuoteExpired");
            if ((await catalog.ReadAsync(workspace, project, token))?.Version != row.ProjectVersion) return new("Billing.QuoteChanged");
            row.AcceptedUtc = Now;
            Audit(member.Actor, project, "Project", "QuoteAccepted", "Billing");
            return new(Reference: quote);
        }, token);

    private static QuoteView Quote(QuoteRecord row, QuoteSnapshot data, long? available) =>
        new(row.Reference, row.ProjectId, row.ProjectVersion, row.ExpiresUtc, row.AcceptedUtc, data.Selection, data.Lines, row.Required, available);

    private static bool IsImage(BillingService service) => service is >= BillingService.BackgroundRemoval and <= BillingService.ImageVariation;
    private static long Quantity(PriceUnit unit, bool image, int products, int images, int languages, int variations) =>
        unit switch
        {
            PriceUnit.Product => products,
            PriceUnit.Image => images,
            PriceUnit.Language => (long)(image ? images : products) * languages,
            PriceUnit.Output => image ? (long)images * variations : (long)products * languages,
            PriceUnit.Operation => 1,
            _ => throw new ArgumentOutOfRangeException(nameof(unit))
        };

    private static BillingService[] Defaults(Enhancement enhancements)
    {
        (Enhancement Preference, BillingService[] Services)[] map =
        [
            (Enhancement.RemoveBackground, [BillingService.BackgroundRemoval]),
            (Enhancement.ImproveLighting, [BillingService.ImageEnhancement, BillingService.LightingCorrection]),
            (Enhancement.ResizeImages, [BillingService.ImageResize]),
            (Enhancement.GenerateBackground, [BillingService.BackgroundGeneration]),
            (Enhancement.OverlayDimensions, [BillingService.DimensionOverlay]),
            (Enhancement.ImproveTitle, [BillingService.ProductTitle]),
            (Enhancement.ShortDescription, [BillingService.ShortDescription]),
            (Enhancement.DetailedDescription, [BillingService.LongDescription]),
            (Enhancement.Seo, [BillingService.SeoTitle, BillingService.SeoDescription, BillingService.Keywords]),
            (Enhancement.GenerateContent, [BillingService.BilingualContent])
        ];
        return map.Where(item => enhancements.HasFlag(item.Preference)).SelectMany(item => item.Services).ToArray();
    }
}
