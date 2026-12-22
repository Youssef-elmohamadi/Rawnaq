using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Rawnaq.Application.Storage;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure.Projects;

public static class CatalogUploadMaintenance
{
    public static async Task<int> CleanupAsync(IServiceProvider services, CancellationToken token = default)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<CatalogUploadCleanup>().RunAllAsync(100, token);
    }
}

internal sealed class CatalogUploadCleanup(RawnaqDbContext database, IFileStorage storage, TimeProvider time,
    ILogger<CatalogUploadCleanup> logger)
{
    internal async Task ExpirePendingAsync(long workspace, long project, long upload)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            var now = time.GetUtcNow().UtcDateTime;
            await database.Set<CatalogUpload>().Where(row => row.AccountId == workspace && row.ProjectId == project &&
                    row.Id == upload && row.State == UploadState.Pending)
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.ExpiresAtUtc, now), timeout.Token);
        }
        catch (Exception error) when (error is DbException or OperationCanceledException or InvalidOperationException)
        {
            logger.LogWarning("An upload reservation could not be expired early. Its original expiry still applies.");
        }
    }

    internal Task<int> RunAllAsync(int limit, CancellationToken token) =>
        RunAsync(database.Set<CatalogUpload>(), limit, token);

    internal Task<int> RunForProjectAsync(long workspace, long project, int limit, CancellationToken token) =>
        RunAsync(database.Set<CatalogUpload>().Where(row => row.AccountId == workspace && row.ProjectId == project), limit, token);

    private async Task<int> RunAsync(IQueryable<CatalogUpload> uploads, int limit, CancellationToken token)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var expired = uploads.Where(row => (row.State == UploadState.Pending || row.State == UploadState.Cleaning)
            && row.ExpiresAtUtc <= now);
        var candidates = await expired.AsNoTracking().OrderBy(row => row.ExpiresAtUtc).ThenBy(row => row.Id).Take(limit).ToListAsync(token);
        var count = 0;
        foreach (var file in candidates)
        {
            var until = time.GetUtcNow().UtcDateTime.AddMinutes(10);
            until = until.AddTicks(-(until.Ticks % 10));
            if (await expired.Where(row => row.Id == file.Id).ExecuteUpdateAsync(setters =>
                    setters.SetProperty(row => row.State, UploadState.Cleaning).SetProperty(row => row.ExpiresAtUtc, until), token) == 0)
                continue;
            using var lease = CancellationTokenSource.CreateLinkedTokenSource(token);
            lease.CancelAfter(TimeSpan.FromMinutes(8));
            try
            {
                var images = database.Set<CatalogImage>().Where(row => row.AccountId == file.AccountId &&
                    row.ProjectId == file.ProjectId && row.UploadId == file.Id);
                long cursor = 0;
                while (true)
                {
                    var batch = await images.Where(row => row.Id > cursor).OrderBy(row => row.Id).Take(64)
                        .Select(row => new { row.Id, row.StorageKey }).ToListAsync(lease.Token);
                    if (batch.Count == 0) break;
                    foreach (var image in batch)
                    {
                        await storage.DeleteAsync(ImportFiles.ThumbnailKey(image.StorageKey), lease.Token);
                        if (image.StorageKey != file.StorageKey) await storage.DeleteAsync(image.StorageKey, lease.Token);
                    }
                    cursor = batch[^1].Id;
                }
                await storage.DeleteAsync(file.StorageKey, lease.Token);
                count += await uploads.Where(row => row.Id == file.Id && row.State == UploadState.Cleaning && row.ExpiresAtUtc == until)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.State, UploadState.Removed), lease.Token);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException ||
                error is OperationCanceledException && !token.IsCancellationRequested)
            {
                logger.LogWarning("An abandoned catalog upload could not be removed from private storage and can be retried.");
            }
        }
        return count;
    }
}
