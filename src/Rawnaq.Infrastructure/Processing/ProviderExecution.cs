using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Processing;
using Rawnaq.Domain.Billing;
using Rawnaq.Domain.Processing;
using Rawnaq.Infrastructure.Projects;
using SkiaSharp;

namespace Rawnaq.Infrastructure.Processing;

internal sealed partial class ProcessingService
{
    private async Task<bool> NextRouteAsync(AiOperation row, AiJob job, AiFailure reason, CancellationToken token)
    {
        var current = Read<AiSnapshot>(row.Snapshot);
        if (job.AccountId == null || job.State == AiJobState.Cancelling || !current.Provider.AllowFallback ||
            current.Alternatives is not { Length: > 0 } chain ||
            reason is not (AiFailure.Quota or AiFailure.Unavailable or AiFailure.TimedOut or AiFailure.Interrupted)) return false;
        var state = await RouteStateAsync(await WorkersCoreAsync(token), token);
        if (state.Documents[row.ProviderId].Public is { Active: true, Policy.Archived: false, AllowFallback: true } &&
            state.Table.Pins.TryGetValue(row.Service, out var selection))
        {
            var approved = Chain(selection);
            var source = Pin(new(row.ProviderId, current.Provider, current.Credential, current.ModelVersion));
            if (!approved.Contains(source)) return false;
            var choices = Choices(state, row.Service, false).Where(r => r.Settings.AllowFallback).ToArray();
            for (var i = 0; i < chain.Length; i++)
            {
                var candidate = chain[i];
                var pin = Pin(candidate);
                if (!approved.Contains(pin) || !choices.Any(r => Pin(r) == pin) ||
                    (candidate.Credential != null ? !health.Online || state.Documents[candidate.Id].BackoffUntil > Now :
                        !state.Workers.Any(w => SupportsWorker(w, candidate.Settings, true, Now)))) continue;
                Audit(job.ActorId, "AiProvider", row.ProviderId, "AiFallbackFrom", row.Id.ToString("N"));
                row.ProviderId = candidate.Id;
                row.Model = candidate.Settings.Model;
                row.Kind = candidate.Settings.Kind;
                row.Snapshot = Json(current with { Provider = candidate.Settings, Credential = candidate.Credential,
                    ModelVersion = candidate.ModelVersion, Alternatives = chain[(i + 1)..], RouteStart = row.Attempts });
                row.State = AiOperationState.Pending;
                row.Error = AiFailure.None;
                row.AvailableUtc = Now;
                row.WorkerId = null;
                row.LeaseId = null;
                row.LeaseUntilUtc = null;
                Audit(job.ActorId, "AiProvider", row.ProviderId, "AiFallbackTo", row.Id.ToString("N"));
                return true;
            }
        }
        return false;
    }

    // Only emit validated content fields. Never keep provider envelopes, reasoning, IDs or image bytes.
    private static void StoreSampleResponse(AiOperation row, AiSnapshot snapshot, AiTextOutput? output, AiAttempt attempt)
    {
        if (!snapshot.Playground) return;
        var safe = output == null ? Json(new { images = 1, attempt.InputTokens, attempt.OutputTokens }) :
            Json(new { text = output.Text, keywords = output.Keywords, missing = output.Missing, attributes = output.Attributes });
        row.Snapshot = Json(snapshot with { SafeResponse = safe });
    }

    private static byte[]? Png(Stream? input)
    {
        if (input == null)
        {
            using var sample = new SKBitmap(512, 512);
            using var canvas = new SKCanvas(sample);
            canvas.Clear(SKColors.White);
            using var paint = new SKPaint { Color = SKColors.Blue };
            canvas.DrawCircle(256, 256, 110, paint);
            using var encoded = sample.Encode(SKEncodedImageFormat.Png, 100);
            return encoded.ToArray();
        }
        using var codec = SKCodec.Create(input);
        if (codec == null || codec.Info.Width * (long)codec.Info.Height > 16000000) return null;
        using var bitmap = SKBitmap.Decode(codec);
        using var data = bitmap?.Encode(SKEncodedImageFormat.Png, 100);
        return data != null && data.Size <= AiContracts.ImageLimit ? data.ToArray() : null;
    }

    private async Task<AiExecution> RunProviderAsync(AiOperation row, ProviderDocument doc, AiSnapshot snapshot,
        string key, bool test, CancellationToken token)
    {
        if (!AiContracts.IsImage(row.Service))
        {
            var facts = Read<ProductFacts>(row.Facts!);
            return row.Kind == AiProviderKind.Gemini
                ? await gemini.GenerateAsync(key, row.Model, row.Service, facts, snapshot.PromptTemplate!, test,
                    token, snapshot.MaxOutput, snapshot.Provider.TimeoutSeconds, snapshot.Basic,
                    (test ? doc.Draft ?? doc.Live : doc.Live)?.Models.SingleOrDefault(m => m.Id == row.Model))
                : await gateway.RunAsync(doc, key, snapshot, row.Service, facts, null, token);
        }
        try
        {
            string? asset = null;
            if (row.AccountId is long workspace && row.ProjectId is long project && row.ImageId is long image)
                asset = (await catalog.AssetAsync(workspace, project, image, token))?.Key;
            else if (snapshot.Playground)
                asset = (await Jobs.AsNoTracking().SingleAsync(j => j.Id == row.JobId, token)).SampleImageKey;
            await using var source = asset == null ? null : await storage.OpenAsync(asset, token);
            if (source == null && !test) return new(null, AiFailure.InvalidImage, null, null, 0);
            var bytes = Png(source);
            if (bytes == null) return new(null, AiFailure.InvalidImage, null, null, 0);
            var result = await gateway.RunAsync(doc, key, snapshot, row.Service, null, bytes, token);
            if (result.Image == null) return result;
            using var stream = new MemoryStream(result.Image);
            if (ImportFiles.ReadImage(stream, new(config)).Item1 != "image/png")
                return result with { Failure = AiFailure.InvalidImage, Image = null };
            stream.Position = 0;
            var clean = Png(stream);
            return result with { Image = clean, Failure = clean == null ? AiFailure.InvalidImage : AiFailure.None };
        }
        catch (Exception e) when (e is IntakeException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return new(null, AiFailure.InvalidImage, null, null, 0);
        }
    }
}
