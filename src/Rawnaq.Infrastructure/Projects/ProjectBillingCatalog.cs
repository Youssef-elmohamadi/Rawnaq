using Microsoft.EntityFrameworkCore;
using Rawnaq.Domain.Projects;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure.Projects;

internal sealed record BillableCatalog(Project Project, int Products, int Images, IReadOnlyList<BillableProduct> TrialCandidates);
internal sealed record BillableProduct(long Product, IReadOnlyList<long> Images, int TotalImages);

internal sealed class ProjectBillingCatalog(RawnaqDbContext database)
{
    internal async Task<Project?> ReadAsync(long workspace, long project, CancellationToken token) =>
        await database.Set<Project>().AsNoTracking().SingleOrDefaultAsync(row =>
            row.AccountId == workspace && row.Id == project && row.Status == ProjectStatus.ReadyForProcessing, token);

    internal async Task<BillableCatalog?> MeasureAsync(long workspace, long project, long[] selected,
        long[] trialExcluded, int trialCapacity, CancellationToken token)
    {
        var row = await ReadAsync(workspace, project, token);
        if (row is null) return null;
        var products = database.Set<CatalogProduct>().Where(value => value.AccountId == workspace && value.ProjectId == project && !value.Removed);
        if (selected.Length > 0) products = products.Where(value => selected.Contains(value.Id));
        var count = await products.CountAsync(token);
        if (count == 0 || selected.Length > 0 && count != selected.Length) return null;

        var images = database.Set<CatalogImage>().Where(value => value.AccountId == workspace && value.ProjectId == project &&
            !value.Removed && value.ProductId.HasValue && products.Any(product => product.Id == value.ProductId) &&
            database.Set<CatalogUpload>().Any(upload => upload.AccountId == workspace && upload.ProjectId == project &&
                upload.Id == value.UploadId && upload.State == UploadState.Available));
        var candidates = new List<BillableProduct>(trialCapacity);
        if (trialCapacity > 0)
        {
            var ids = await products.Where(value => !trialExcluded.Contains(value.Id)).OrderBy(value => value.Id)
                .Select(value => value.Id).Take(trialCapacity).ToListAsync(token);
            foreach (var id in ids)
            {
                var originals = images.Where(value => value.ProductId == id);
                var selectedImages = await originals.OrderBy(value => value.Order).ThenBy(value => value.Id)
                    .Select(value => value.Id).Take(3).ToListAsync(token);
                candidates.Add(new(id, selectedImages, await originals.CountAsync(token)));
            }
        }
        return new(row, count, await images.CountAsync(token), candidates);
    }
}
