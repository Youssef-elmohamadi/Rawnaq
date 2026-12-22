using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Processing;

namespace Rawnaq.Infrastructure.Processing;

internal sealed partial class ProcessingService
{
    private bool Expired(AiJob job) => job.EndedUtc is { } ended && ended <= Now.AddDays(job.AccountId.HasValue ? -30 : -1);

    public async Task<AiFile?> PlaygroundSourceAsync(Guid id, CancellationToken token)
    {
        if (await ManageAsync(token) is not { } actor) return null;
        var job = await Jobs.AsNoTracking().SingleOrDefaultAsync(row => row.Id == id && row.AccountId == null && row.ActorId == actor, token);
        if (job?.SampleImageKey is not { } key || Expired(job)) return null;
        await using var probe = await storage.OpenAsync(key, token);
        if (probe is null) return null;
        var header = new byte[12];
        var count = await probe.ReadAtLeastAsync(header, header.Length, false, token);
        if (count < header.Length) return null;
        var type = header[0] == 0xff && header[1] == 0xd8 ? "image/jpeg" :
            header.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ? "image/png" :
            header.AsSpan(0, 4).SequenceEqual("RIFF"u8) && header.AsSpan(8, 4).SequenceEqual("WEBP"u8) ? "image/webp" : null;
        return type is not null && await storage.OpenAsync(key, token) is { } stream ? new(stream, type) : null;
    }

    public async Task<int> CleanupAsync(CancellationToken token)
    {
        await retention.ScheduleAsync(token);
        var sampleCutoff = Now.AddDays(-1);
        var merchantCutoff = Now.AddDays(-30);
        var sevenDayCutoff = Now.AddDays(-7);
        var expired = Jobs.AsNoTracking().Where(row => row.EndedUtc != null &&
            (row.AccountId == null ? row.EndedUtc <= sampleCutoff : row.EndedUtc <= merchantCutoff &&
                database.Set<AiAssetNotice>().Any(notice => notice.JobId == row.Id && notice.Days == 7 && notice.SentUtc <= sevenDayCutoff) &&
                database.Set<AiAssetNotice>().Any(notice => notice.JobId == row.Id && notice.Days == 1 && notice.SentUtc <= sampleCutoff)));
        var results = await Operations.AsNoTracking().Where(row => row.ResultKey != null && expired.Any(job => job.Id == row.JobId))
            .OrderBy(row => row.Id).Select(row => new { row.Id, Key = row.ResultKey! }).Take(100).ToListAsync(token);
        foreach (var result in results)
        {
            await storage.DeleteAsync(result.Key, token);
            await Operations.Where(row => row.Id == result.Id && row.ResultKey == result.Key)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.ResultKey, (string?)null).SetProperty(row => row.ResultType, (string?)null), token);
        }
        var samples = await expired.Where(row => row.SampleImageKey != null).OrderBy(row => row.EndedUtc).ThenBy(row => row.Id)
            .Select(row => new { row.Id, Key = row.SampleImageKey! }).Take(100).ToListAsync(token);
        foreach (var sample in samples)
        {
            await storage.DeleteAsync(sample.Key, token);
            await Jobs.Where(row => row.Id == sample.Id && row.SampleImageKey == sample.Key)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.SampleImageKey, (string?)null), token);
        }
        return results.Count + samples.Count;
    }
}
