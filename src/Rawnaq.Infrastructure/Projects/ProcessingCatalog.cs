using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Processing;
using Rawnaq.Application.Projects;
using Rawnaq.Domain.Projects;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure.Projects;

internal sealed record ProcessingProduct(long Id, ProductFacts Facts, string? Dimensions, long[] Images);

internal sealed class ProcessingCatalog(RawnaqDbContext database)
{
    internal Task<Project?> ProjectAsync(long workspace, long project, CancellationToken token) =>
        database.Set<Project>().SingleOrDefaultAsync(row => row.AccountId == workspace && row.Id == project, token);

    internal async Task<IReadOnlyList<ProcessingProduct>?> ReadAsync(Project project, long[] selection, int limit,
        bool includeImages, CancellationToken token)
    {
        var store = await database.Stores.AsNoTracking().SingleAsync(row => row.AccountId == project.AccountId && row.Id == project.StoreId, token);
        var products = database.Set<CatalogProduct>().AsNoTracking().Where(row => row.AccountId == project.AccountId &&
            row.ProjectId == project.Id && !row.Removed && row.Issues == null);
        if (selection.Length > 0) products = products.Where(row => selection.Contains(row.Id));
        var rows = await products.OrderBy(row => row.Id).Take(limit + 1).ToListAsync(token);
        if (rows.Count == 0 || rows.Count > limit || selection.Length > 0 && selection.Length != rows.Count) return null;
        var ids = rows.Select(row => row.Id).ToArray();
        var assets = includeImages
            ? await Images(project.AccountId, project.Id).Where(image => image.ProductId.HasValue && ids.Contains(image.ProductId.Value))
                .OrderBy(row => row.Order).ThenBy(row => row.Id).Select(row => new { row.Id, row.ProductId }).Take(limit + 1).ToListAsync(token)
            : [];
        if (assets.Count > limit) return null;
        var images = assets.ToLookup(row => row.ProductId!.Value, row => row.Id);
        var result = new List<ProcessingProduct>(rows.Count);
        foreach (var row in rows)
        {
            var values = JsonSerializer.Deserialize<Dictionary<ProductField, string>>(row.ValuesJson) ?? [];
            string Get(ProductField field) => values.GetValueOrDefault(field) ?? "";
            var dimensions = Get(ProductField.Dimensions).Trim();
            var facts = AiContracts.Normalize(new(Get(ProductField.Name), Get(ProductField.Description), Get(ProductField.Category),
                string.IsNullOrWhiteSpace(Get(ProductField.Brand)) ? store.Name : Get(ProductField.Brand), Get(ProductField.Attributes),
                project.Overrides.Audience ?? project.Brand.Audience ?? "", (project.Overrides.Tone ?? project.Brand.Tone)?.ToString() ?? "",
                "", store.Description ?? "", project.Overrides.Instructions ?? project.Brand.Instructions ?? "",
                string.Join(" ", project.Overrides.PrimaryColor ?? project.Brand.PrimaryColor, project.Overrides.SecondaryColor ?? project.Brand.SecondaryColor),
                store.Category ?? "", Get(ProductField.Sku)));
            result.Add(new(row.Id, facts, AiContracts.Measurement(dimensions) ? dimensions : null, images[row.Id].ToArray()));
        }
        return result;
    }

    internal Task<(string Key, string Type)?> AssetAsync(long workspace, long project, long image, CancellationToken token) =>
        Images(workspace, project).Where(row => row.Id == image).Select(row => new ValueTuple<string, string>?(new(row.StorageKey, row.MediaType)))
            .SingleOrDefaultAsync(token);

    private IQueryable<CatalogImage> Images(long workspace, long project) =>
        database.Set<CatalogImage>().AsNoTracking().Where(row => row.AccountId == workspace && row.ProjectId == project && !row.Removed &&
            database.Set<CatalogUpload>().Any(upload => upload.AccountId == workspace && upload.ProjectId == project &&
                upload.Id == row.UploadId && upload.State == UploadState.Available));
}
