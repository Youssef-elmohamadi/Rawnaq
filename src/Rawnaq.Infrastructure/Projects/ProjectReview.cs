using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rawnaq.Application.Projects;
using Rawnaq.Domain.Projects;

namespace Rawnaq.Infrastructure.Projects;

internal sealed partial class ProjectService
{
    private const Enhancement ImageOptions = Enhancement.RemoveBackground | Enhancement.ImproveLighting | Enhancement.ResizeImages |
        Enhancement.GenerateBackground | Enhancement.OverlayDimensions;
    private const string DuplicateSkuIssue = "Project.DuplicateSku";
    private static readonly SemaphoreSlim LegacyThumbnailDecode = new(1);

    public async Task<ReviewPage?> ReviewAsync(long workspace, long project, string? search, CatalogFilter filter, int page, CancellationToken token)
    {
        if (!await CanReadAsync(workspace, project, token)) return null;
        var images = Images(workspace, project);
        var products = Products(workspace, project);
        var duplicateSkus = DuplicateSkus(products);
        var rows = products;
        if (CleanSearch(search) is { } term)
            rows = rows.Where(row => (row.Name != null && row.Name.Contains(term)) || (row.Sku != null && row.Sku.Contains(term)));
        var needsImages = await Projects(workspace).Where(row => row.Id == project)
            .AnyAsync(row => (row.Enhancements & ImageOptions) != 0, token);
        rows = filter switch
        {
            CatalogFilter.Invalid => rows.Where(row => row.Issues != null || duplicateSkus.Contains(row.Sku)),
            CatalogFilter.Incomplete => rows.Where(row => row.Issues != null || duplicateSkus.Contains(row.Sku) ||
                needsImages && !images.Any(image => image.ProductId == row.Id)),
            CatalogFilter.WithoutImages => rows.Where(row => !images.Any(image => image.ProductId == row.Id)),
            _ => rows
        };
        var total = await rows.CountAsync(token);
        var (selected, pages) = Pagination(total, page);
        var entries = await rows.OrderBy(row => row.Id).Skip((selected - 1) * PageSize).Take(PageSize)
            .Select(product => new ProductRow(product.Id, product.Sku, product.Name, product.Category,
                images.Count(image => image.ProductId == product.Id),
                images.Where(image => image.ProductId == product.Id).OrderBy(image => image.Order).ThenBy(image => image.Id)
                    .Select(image => (long?)image.Id).FirstOrDefault(),
                ProductIssues(product.Issues, duplicateSkus.Contains(product.Sku)), product.SourceRow)).ToListAsync(token);
        var invalid = products.Where(row => row.Issues != null || duplicateSkus.Contains(row.Sku));
        var summary = new IntakeSummary(await products.CountAsync(token), await images.CountAsync(token),
            await products.CountAsync(row => images.Any(image => image.ProductId == row.Id), token),
            await products.CountAsync(row => row.Issues != null || duplicateSkus.Contains(row.Sku) ||
                needsImages && !images.Any(image => image.ProductId == row.Id), token),
            await images.CountAsync(row => row.ProductId == null, token), await invalid.CountAsync(token),
            await images.CountAsync(row => row.Match == MatchState.Conflict, token),
            await images.CountAsync(row => row.Match == MatchState.Automatic, token),
            await images.CountAsync(row => row.Match == MatchState.Manual && row.ProductId != null, token));
        return new(entries, summary, selected, pages, total);
    }

    public async Task<ProductView?> ProductAsync(long workspace, long project, long product, CancellationToken token)
    {
        if (!await CanReadAsync(workspace, project, token)) return null;
        var row = await Products(workspace, project).AsNoTracking().SingleOrDefaultAsync(value => value.Id == product, token);
        if (row is null) return null;
        var original = row.OriginalJson is null ? null : JsonSerializer.Deserialize<string[]>(row.OriginalJson);
        var images = await Images(workspace, project).Where(image => image.ProductId == product).OrderBy(image => image.Order).ThenBy(image => image.Id)
            .Take(PageSize).Select(image => new ProjectImage(image.Id, image.Name, product, row.Name, image.Match, image.Order)).ToListAsync(token);
        var duplicate = row.Sku is not null && await Products(workspace, project)
            .AnyAsync(product => product.Id != row.Id && product.Sku == row.Sku, token);
        return new(row.Id, ProductValues(row), original, row.SourceRow, ProductIssues(row.Issues, duplicate), images);
    }

    public Task<ProjectResult> SaveProductAsync(long workspace, long project, long? product, Guid version,
        IReadOnlyDictionary<ProductField, string?> values, CancellationToken token) =>
        ChangeAsync(workspace, project, version, product.HasValue ? "ProjectProductEdited" : "ProjectProductAdded", async (row, cancellation) =>
        {
            if (!CanChangeIntake(row)) return new("Project.ReadOnly");
            var input = values.Where(pair => !string.IsNullOrWhiteSpace(pair.Value))
                .ToDictionary(pair => pair.Key, pair => pair.Value!);
            if (CatalogRules.ValidationIssues(input).FirstOrDefault() is { Key: not null } issue)
                return new(issue.Key, Field: $"values[{issue.Field}]");
            var products = Products(workspace, project);
            var current = product.HasValue ? await products.SingleOrDefaultAsync(value => value.Id == product, cancellation) : null;
            if (product.HasValue && current is null) return new("Project.Missing");
            if (input.GetValueOrDefault(ProductField.Sku)?.Trim() is { } sku && await products
                    .AnyAsync(value => value.Id != product && value.Sku == sku, cancellation))
                return new(DuplicateSkuIssue, Field: "values[Sku]");

            if (current is null)
            {
                if (await products.CountAsync(cancellation) >= limits.Products) return new("Project.RowLimit");
                current = new() { AccountId = workspace, ProjectId = project };
                database.Add(current);
            }
            else await Keys(workspace, project).Where(key => key.ProductId == current.Id).ExecuteDeleteAsync(cancellation);
            SetProduct(current, input);
            await database.SaveChangesAsync(cancellation);
            database.AddRange(MatchKeys(current, input));
            await database.SaveChangesAsync(cancellation);
            await ResetAutomaticAsync(workspace, project, cancellation);
            await RefreshReviewStepAsync(row, cancellation);
            if (row.Step == ProjectStep.Review) await MatchImagesAsync(workspace, project, cancellation);
            return new(Id: current.Id);
        }, token);

    public Task<ProjectResult> RemoveProductsAsync(long workspace, long project, Guid version, IReadOnlyList<long> products, CancellationToken token) =>
        ChangeAsync(workspace, project, version, products.Count == 1 ? "ProjectProductRemoved" : "ProjectProductsRemoved", async (row, cancellation) =>
        {
            if (!CanChangeIntake(row)) return new("Project.ReadOnly");
            if (products.Count is < 1 or > 100 || products.Any(id => id <= 0)) return new("Project.SelectionRequired");
            var selected = Products(workspace, project).Where(value => products.Contains(value.Id));
            if (await selected.CountAsync(cancellation) != products.Distinct().Count()) return new("Project.Missing");
            await ApplyProductRemovalAsync(workspace, project, selected, cancellation);
            await ResetAutomaticAsync(workspace, project, cancellation);
            await RefreshReviewStepAsync(row, cancellation);
            if (row.Step == ProjectStep.Review) await MatchImagesAsync(workspace, project, cancellation);
            return new();
        }, token);

    private async Task ApplyProductRemovalAsync(long workspace, long project, IQueryable<CatalogProduct> products, CancellationToken token)
    {
        var ids = products.Select(row => row.Id);
        await Images(workspace, project).Where(image => image.ProductId.HasValue && ids.Contains(image.ProductId.Value))
            .ExecuteUpdateAsync(setters => setters.SetProperty(image => image.ProductId, (long?)null)
                .SetProperty(image => image.Match, MatchState.Unmatched).SetProperty(image => image.Order, 0), token);
        await Keys(workspace, project).Where(key => ids.Contains(key.ProductId)).ExecuteDeleteAsync(token);
        await products.ExecuteUpdateAsync(setters => setters.SetProperty(product => product.Removed, true), token);
    }

    private async Task RefreshReviewStepAsync(Project row, CancellationToken token)
    {
        var pending = await PendingMappingAsync(row.AccountId, row.Id, token);
        row.UpdateIntake(pending ? ProjectStep.Mapping : ProjectStep.Review, pending);
    }

    public Task<ProjectResult> ConfirmAsync(long workspace, long project, Guid version, CancellationToken token) =>
        ChangeAsync(workspace, project, version, "ProjectImportConfirmed", async (row, cancellation) =>
        {
            if (!CanChangeIntake(row)) return new("Project.ReadOnly");
            if (await PendingMappingAsync(workspace, project, cancellation)) return new("Project.ConfirmMapping");
            if (!await Products(workspace, project).AnyAsync(cancellation)) return new("Project.ConfirmEmpty");
            var products = Products(workspace, project);
            if (await products.AnyAsync(product => product.Issues != null, cancellation) ||
                await DuplicateSkus(products).AnyAsync(cancellation))
                return new("Project.ConfirmInvalid");
            await MatchImagesAsync(workspace, project, cancellation);
            if (await Images(workspace, project).AnyAsync(image => image.Match == MatchState.Conflict, cancellation))
                return new("Project.ConfirmConflicts");
            row.Confirm(Now);
            return new();
        }, token, repeatConfirmation: true);

    public async Task<ImagePage?> ImagesAsync(long workspace, long project, MatchState? filter, long? product, int page, CancellationToken token)
    {
        if (!await CanReadAsync(workspace, project, token)) return null;
        var images = Images(workspace, project);
        if (filter is { } state && Enum.IsDefined(state))
            images = state == MatchState.Unmatched ? images.Where(image => image.ProductId == null) : images.Where(image => image.Match == state);
        string? productName = null;
        if (product is { } id)
        {
            var selectedProduct = await Products(workspace, project).Where(row => row.Id == id)
                .Select(row => new { row.Name }).SingleOrDefaultAsync(token);
            if (selectedProduct is null) return null;
            productName = selectedProduct.Name;
            images = images.Where(image => image.ProductId == id);
        }
        var count = await images.CountAsync(token);
        var (selected, pages) = Pagination(count, page);
        var items = await (from image in images
                           orderby image.Order, image.Id
                           select new ProjectImage(image.Id, image.Name, image.ProductId,
                               Products(workspace, project).Where(value => value.Id == image.ProductId).Select(value => value.Name).FirstOrDefault(),
                               image.Match, image.Order)).Skip((selected - 1) * PageSize).Take(PageSize).ToListAsync(token);
        return new(items, selected, pages) { ProductName = productName };
    }

    public async Task<IReadOnlyList<ProductRow>> ImageCandidatesAsync(long workspace, long project, long image, CancellationToken token)
    {
        if (!await CanReadAsync(workspace, project, token)) return [];
        var name = await Images(workspace, project).Where(value => value.Id == image).Select(value => value.Name).SingleOrDefaultAsync(token);
        if (name is null) return [];
        foreach (var priority in CatalogRules.ImageKeys(name))
        {
            if (priority.Length == 0) continue;
            var ids = Keys(workspace, project).Where(key => priority.Contains(key.Digest)).Select(key => key.ProductId);
            var matches = await Products(workspace, project).Where(product => ids.Contains(product.Id))
                .OrderBy(product => product.Id).Take(PageSize)
                .Select(product => new ProductRow(product.Id, product.Sku, product.Name, product.Category, 0, null, product.Issues, product.SourceRow))
                .ToListAsync(token);
            if (matches.Count > 0) return matches;
        }
        return [];
    }

    public Task<ProjectResult> MatchAsync(long workspace, long project, Guid version, CancellationToken token) =>
        ChangeAsync(workspace, project, version, "ProjectImagesMatched", async (row, cancellation) =>
        {
            if (!CanChangeIntake(row) || row.Status == ProjectStatus.ReadyForProcessing) return new("Project.ReadOnly");
            if (await PendingMappingAsync(workspace, project, cancellation)) return new("Project.ConfirmMapping");
            await MatchImagesAsync(workspace, project, cancellation);
            await RefreshReviewStepAsync(row, cancellation);
            return new();
        }, token);

    private async Task MatchImagesAsync(long workspace, long project, CancellationToken token)
    {
        var images = Images(workspace, project).Where(image => image.Match == MatchState.Unmatched || image.Match == MatchState.Conflict);
        long cursor = 0;
        while (true)
        {
            var batch = await images.Where(image => image.Id > cursor).OrderBy(image => image.Id).Take(64).ToListAsync(token);
            if (batch.Count == 0) break;
            var priorities = batch.Select(image => CatalogRules.ImageKeys(image.Name)).ToArray();
            var digests = priorities.SelectMany(levels => levels.SelectMany(keys => keys)).Distinct().ToArray();
            var candidates = await Keys(workspace, project).Where(key => digests.Contains(key.Digest))
                .GroupBy(key => key.Digest).Select(group => new
                {
                    Digest = group.Key, Matches = group.Count(), Product = group.Min(key => key.ProductId)
                }).ToDictionaryAsync(row => row.Digest, token);
            for (var index = 0; index < batch.Count; index++)
            {
                var image = batch[index];
                foreach (var level in priorities[index])
                {
                    var found = level.Where(candidates.ContainsKey).Select(key => candidates[key]).ToArray();
                    if (found.Length == 0) continue;
                    var product = found[0].Product;
                    if (found.Any(result => result.Matches != 1 || result.Product != product))
                        image.Match = MatchState.Conflict;
                    else
                    {
                        image.Match = MatchState.Automatic;
                        image.ProductId = product;
                        image.Order = 100000;
                    }
                    break;
                }
            }
            cursor = batch[^1].Id;
            await database.SaveChangesAsync(token);
            foreach (var image in batch) database.Entry(image).State = EntityState.Detached;
        }
    }

    private Task<int> ResetAutomaticAsync(long workspace, long project, CancellationToken token) =>
        Images(workspace, project).Where(image => image.Match == MatchState.Automatic || image.Match == MatchState.Conflict)
            .ExecuteUpdateAsync(setters => setters.SetProperty(image => image.ProductId, (long?)null)
                .SetProperty(image => image.Match, MatchState.Unmatched).SetProperty(image => image.Order, 0), token);

    public Task<ProjectResult> ChangeImageAsync(long workspace, long project, long image, Guid version, long? product,
        bool remove, bool primary, int order, CancellationToken token) =>
        ChangeAsync(workspace, project, version, remove ? "ProjectImageRemoved" : "ProjectImageChanged", async (row, cancellation) =>
        {
            if (!CanChangeIntake(row)) return new("Project.ReadOnly");
            var current = await Images(workspace, project).SingleOrDefaultAsync(value => value.Id == image, cancellation);
            if (current is null) return new("Project.Missing");
            if (remove)
            {
                current.Removed = true;
                current.ProductId = null;
            }
            else
            {
                if (order is < 0 or > 25000) return new("Project.ImageOrder", Field: "order");
                if (primary && !product.HasValue) return new("Project.ImageProduct", Field: "product");
                if (product is { } id && !await Products(workspace, project).AnyAsync(value => value.Id == id, cancellation))
                    return new("Project.ImageProduct", Field: "product");
                current.ProductId = product;
                current.Order = order == 0 ? 100000 : order;
                current.Match = MatchState.Manual;
                if (primary && product.HasValue)
                {
                    await Images(workspace, project).Where(value => value.ProductId == product && value.Id != image && value.Order == 0)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(value => value.Order, 1), cancellation);
                    current.Order = 0;
                }
            }
            await RefreshReviewStepAsync(row, cancellation);
            return new();
        }, token);

    public Task<IntakeFile?> OpenImageAsync(long workspace, long project, long image, CancellationToken token) =>
        OpenImageFileAsync(workspace, project, image, false, token);

    public Task<IntakeFile?> OpenThumbnailAsync(long workspace, long project, long image, CancellationToken token) =>
        OpenImageFileAsync(workspace, project, image, true, token);

    private async Task<IntakeFile?> OpenImageFileAsync(long workspace, long project, long image, bool thumbnail, CancellationToken token)
    {
        if (!await CanReadAsync(workspace, project, token)) return null;
        var file = await Images(workspace, project).Where(row => row.Id == image)
            .Select(row => new { row.StorageKey, row.MediaType, row.Name }).SingleOrDefaultAsync(token);
        if (file is null) return null;
        try
        {
            var name = Path.GetFileName(file.Name);
            if (!thumbnail)
            {
                var original = await storage.OpenAsync(file.StorageKey, token);
                return original is null ? null : new(original, file.MediaType, name);
            }

            var stream = await storage.OpenAsync(ImportFiles.ThumbnailKey(file.StorageKey), token)
                ?? await ReadLegacyThumbnailAsync(file.StorageKey, token);
            return stream is null ? null : new(stream, "image/webp", Path.ChangeExtension(name, ".webp"));
        }
        catch (Exception error) when (error is IntakeException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("A private product image could not be opened.");
            return null;
        }
    }

    private async Task<Stream?> ReadLegacyThumbnailAsync(string key, CancellationToken token)
    {
        await LegacyThumbnailDecode.WaitAsync(token);
        try
        {
            await using var original = await storage.OpenAsync(key, token);
            if (original is null) return null;
            await using var spool = ImportFiles.Temporary();
            await ImportFiles.CopyAsync(original, spool, limits.ImageBytes, token);
            token.ThrowIfCancellationRequested();
            var (_, thumbnail) = ImportFiles.ReadImage(spool, limits);
            return new MemoryStream(thumbnail, writable: false);
        }
        finally
        {
            LegacyThumbnailDecode.Release();
        }
    }

    private static Dictionary<ProductField, string> ProductValues(CatalogProduct row) =>
        JsonSerializer.Deserialize<Dictionary<ProductField, string>>(row.ValuesJson) ?? [];

    private static IQueryable<string?> DuplicateSkus(IQueryable<CatalogProduct> products) =>
        products.Where(product => product.Sku != null).GroupBy(product => product.Sku)
            .Where(group => group.Count() > 1).Select(group => group.Key);

    private static string? ProductIssues(string? issues, bool duplicateSku) =>
        duplicateSku ? (issues is null ? DuplicateSkuIssue : issues + "|" + DuplicateSkuIssue) : issues;

    private static IEnumerable<CatalogMatchKey> MatchKeys(CatalogProduct product, IReadOnlyDictionary<ProductField, string> values) =>
        CatalogRules.ProductKeys(values).Distinct().Select(digest => new CatalogMatchKey
        {
            AccountId = product.AccountId, ProjectId = product.ProjectId, ProductId = product.Id, Digest = digest
        });

    private static void SetProduct(CatalogProduct row, IReadOnlyDictionary<ProductField, string> values, string? sourceIssue = null)
    {
        row.ValuesJson = JsonSerializer.Serialize(values.Where(pair => !string.IsNullOrWhiteSpace(pair.Value))
            .ToDictionary(pair => pair.Key, pair => pair.Value));
        row.Sku = SearchField(ProductField.Sku);
        row.Name = SearchField(ProductField.Name);
        row.Category = SearchField(ProductField.Category);
        var issues = CatalogRules.Validate(values.Where(pair => !string.IsNullOrWhiteSpace(pair.Value))
            .ToDictionary(pair => pair.Key, pair => pair.Value)).ToList();
        if (sourceIssue is not null) issues.Add(sourceIssue);
        row.Issues = issues.Count == 0 ? null : string.Join('|', issues);

        string? SearchField(ProductField field) => values.GetValueOrDefault(field)?.Trim() is { } value
            ? value[..Math.Min(value.Length, CatalogRules.MaxLength(field))] : null;
    }
}
