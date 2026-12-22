using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Processing;
using Rawnaq.Domain.Processing;
using Rawnaq.Infrastructure.Projects;
using SkiaSharp;

namespace Rawnaq.Infrastructure.Processing;

internal sealed partial class ProcessingService
{
    private const int LeaseSeconds = 45;

    private async Task<AiWorkerRecord?> VerifyWorkerAsync(WorkerCredentials worker, CancellationToken token)
    {
        if (worker.Id == Guid.Empty || worker.Secret.Length is < 43 or > 100) return null;
        var record = await Workers.AsNoTracking().SingleOrDefaultAsync(row => row.Id == worker.Id && row.Active, token);
        if (record is null || !AiContracts.Hash(record.SecretHash)) return null;
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(worker.Secret));
        return CryptographicOperations.FixedTimeEquals(digest, Convert.FromHexString(record.SecretHash)) ? record : null;
    }

    private void Observe(AiWorkerRecord worker, WorkerHello hello)
    {
        Workers.Attach(worker);
        worker.SeenUtc = Now;
        worker.ImageReady = worker.Images && hello.Images;
        worker.Models = worker.ImageReady && hello.ImageModel == AiContracts.SegmentationModel
            ? Json(new[] { AiContracts.SegmentationModel })
            : Json(worker.Text ? hello.Models.Where(m => AiContracts.LocalModel(m) && m != AiContracts.SegmentationModel)
                .Distinct(StringComparer.Ordinal).Take(40).ToArray() : []);
    }

    public Task<bool> HeartbeatAsync(WorkerCredentials worker, WorkerHello hello, CancellationToken token) => WriteAsync(async () =>
    {
        if (hello.Models is null || await VerifyWorkerAsync(worker, token) is not { } record ||
            hello.ImageModel is not null && (hello.ImageModel != AiContracts.SegmentationModel ||
            !record.Images || record.Text || environment.EnvironmentName is not ("Staging" or "Testing" or "Development"))) return false;
        Observe(record, hello);
        // The selected-project laptop uses heartbeat only while paused. Only a scoped poll
        // advertises execution readiness. Keep its model marker separate from legacy Skia.
        if (hello.ImageModel == AiContracts.SegmentationModel) record.ImageReady = false;
        if (hello.ImageModel is null) await RecoverExpiredAsync(token);
        return true;
    }, token);

    public Task<(bool Authorized, WorkerClaim? Claim)> ClaimAsync(WorkerCredentials worker, WorkerPoll request, CancellationToken token) =>
        WriteAsync<(bool Authorized, WorkerClaim? Claim)>(async () =>
        {
            var now = Now;
            if (request.Request == Guid.Empty || Math.Abs((clock.GetUtcNow() - request.SentUtc).TotalMinutes) > 2 ||
                request.Capabilities?.Models is null || await VerifyWorkerAsync(worker, token) is not { } record)
                return (false, null);
            var scoped = request.Capabilities.ImageModel == AiContracts.SegmentationModel;
            if (scoped ? request.Workspace is not > 0 || request.Project is not > 0 ||
                    !record.Images || record.Text || !request.Capabilities.Images ||
                    environment.EnvironmentName is not ("Staging" or "Testing" or "Development")
                : request.Workspace != null || request.Project != null || request.Capabilities.ImageModel != null)
                return (false, null);
            var imageModel = scoped ? AiContracts.SegmentationModel : AiContracts.LocalImageModel;
            Observe(record, request.Capabilities);
            await RecoverExpiredAsync(token, request.Workspace, request.Project);
            var repeated = await Attempts.AsNoTracking().SingleOrDefaultAsync(row => row.WorkerId == worker.Id && row.ClaimRequest == request.Request, token);
            if (repeated is not null)
            {
                var row = await Operations.AsNoTracking().SingleOrDefaultAsync(item => item.Id == repeated.OperationId &&
                    item.LeaseId == repeated.Id && item.State == AiOperationState.Running && item.LeaseUntilUtc > now, token);
                if (row is null || (scoped && (row.AccountId != request.Workspace || row.ProjectId != request.Project ||
                    row.Kind != AiProviderKind.LocalImage)) || row.Kind == AiProviderKind.LocalImage && row.Model != imageModel)
                    return (true, null);
                return (true, await MayAccessAsync(row, token) ? Claim(row) : null);
            }
            if (await Operations.AnyAsync(row => row.WorkerId == worker.Id && row.State == AiOperationState.Running, token))
                return (true, null);

            var modelNames = Read<string[]>(record.Models);
            var pending = await Operations.Where(row => row.State == AiOperationState.Pending && row.AvailableUtc <= now &&
                    (!scoped || row.AccountId == request.Workspace && row.ProjectId == request.Project) &&
                    (row.Kind == AiProviderKind.LocalImage && record.ImageReady && row.Model == imageModel ||
                     !scoped && record.Text && row.Kind == AiProviderKind.Ollama && modelNames.Contains(row.Model)))
                .OrderBy(row => row.AvailableUtc).ThenBy(row => row.Id).Take(96).ToListAsync(token);
            foreach (var row in pending)
            {
                var job = await Jobs.SingleAsync(item => item.Id == row.JobId, token);
                if (job.State == AiJobState.Cancelling) continue;
                if (job.AccountId is { } workspace ? !await AllowedAsync(workspace, job.ActorId, token) :
                    !await staff.CanRunAiSampleAsync(job.ActorId, token))
                {
                    await Work(job.Id).Where(item => item.State == AiOperationState.Pending).ExecuteUpdateAsync(set =>
                        set.SetProperty(item => item.State, AiOperationState.Cancelled).SetProperty(item => item.Error, AiFailure.AccessRevoked), token);
                    await FinishAsync(job, token);
                    continue;
                }

                var provider = await Providers.AsNoTracking().SingleAsync(value => value.Id == row.ProviderId, token);
                var document = Document(provider);
                var settings = document.Public;
                if (!LocalAllowed(settings, row.Service) || settings.Kind != row.Kind || settings.Model != row.Model)
                {
                    row.State = AiOperationState.Failed;
                    row.Error = AiFailure.Unavailable;
                    await database.SaveChangesAsync(token);
                    await FinishAsync(job, token);
                    continue;
                }
                var snapshot = Read<AiSnapshot>(row.Snapshot).Provider;
                var today = now.Date;
                if (await LimitedAsync(row, document, token))
                {
                    if (await NextRouteAsync(row, job, AiFailure.Quota, token)) continue;
                    row.Error = AiFailure.Quota;
                    row.AvailableUtc = now.AddMinutes(1);
                    continue;
                }
                if (await Operations.CountAsync(value => value.ProviderId == row.ProviderId && value.State == AiOperationState.Running, token) >=
                        Math.Min(settings.Concurrency, snapshot.Concurrency))
                    continue;

                row.State = AiOperationState.Running;
                row.LeaseId = Guid.NewGuid();
                row.WorkerId = worker.Id;
                row.LeaseUntilUtc = now.AddSeconds(Math.Min(LeaseSeconds, snapshot.TimeoutSeconds));
                row.Attempts++;
                row.Error = AiFailure.None;
                var reservation = new AiAttempt { Id = row.LeaseId.Value, OperationId = row.Id, WorkerId = worker.Id, ClaimRequest = request.Request,
                    ProviderId = row.ProviderId, ActorId = job.ActorId, StartedUtc = now,
                    ProviderCost = snapshot.EstimatedCost, Currency = snapshot.Currency,
                    CostKind = snapshot.EstimatedCost.HasValue ? AiCostKind.Estimated : AiCostKind.Unknown };
                ReserveAttempt(reservation, row, settings);
                Attempts.Add(reservation);
                job.State = AiJobState.Running;
                if (job.AccountId is { } owner && job.ProjectId is { } project)
                    (await catalog.ProjectAsync(owner, project, token))!.RunProcessing(now);
                return (true, Claim(row));
            }
            return (true, null);
        }, token);

    private static WorkerClaim Claim(AiOperation row)
    {
        var snapshot = Read<AiSnapshot>(row.Snapshot);
        string? facts = null;
        string? instructions = null;
        if (row.Facts is not null)
        {
            var input = Read<ProductFacts>(row.Facts);
            instructions = AiContracts.System;
            facts = Json(new { FactData = input, RequestedDraft = AiContracts.ResolveTemplate(snapshot.PromptTemplate!, input) });
        }
        return new(row.Id, row.LeaseId!.Value, row.LeaseUntilUtc!.Value, row.Service, row.Kind, row.Model,
            snapshot.Provider.TimeoutSeconds, row.Language, instructions, facts, snapshot.Image);
    }

    private IQueryable<AiOperation> Lease(Guid worker, Guid operation, Guid lease) =>
        Operations.Where(row => row.Id == operation && row.LeaseId == lease && row.WorkerId == worker);

    private async Task<bool> MayAccessAsync(AiOperation row, CancellationToken token)
    {
        if (row.State != AiOperationState.Running || row.LeaseUntilUtc <= Now) return false;
        var job = await Jobs.AsNoTracking().SingleAsync(value => value.Id == row.JobId, token);
        return job.AccountId is { } workspace ? await AllowedAsync(workspace, job.ActorId, token) :
            await staff.CanRunAiSampleAsync(job.ActorId, token);
    }

    public Task<bool> RenewAsync(WorkerCredentials worker, Guid operation, Guid lease, CancellationToken token) => WriteAsync(async () =>
    {
        if (await VerifyWorkerAsync(worker, token) is not { } record ||
            await Lease(worker.Id, operation, lease).SingleOrDefaultAsync(token) is not { } row || !await MayAccessAsync(row, token))
            return false;
        var attempt = await Attempts.FindAsync([lease], token);
        var cap = attempt!.StartedUtc.AddSeconds(Read<AiSnapshot>(row.Snapshot).Provider.TimeoutSeconds);
        if (cap <= Now) return false;
        Workers.Attach(record);
        record.SeenUtc = Now;
        var desired = Now.AddSeconds(LeaseSeconds);
        row.LeaseUntilUtc = cap < desired ? cap : desired;
        return true;
    }, token);

    public async Task<AiFile?> AssetAsync(WorkerCredentials worker, Guid operation, Guid lease, CancellationToken token)
    {
        if (await VerifyWorkerAsync(worker, token) is null ||
            await Lease(worker.Id, operation, lease).AsNoTracking().SingleOrDefaultAsync(token) is not { } row ||
            row.Kind != AiProviderKind.LocalImage || !await MayAccessAsync(row, token))
            return null;
        if (row.AccountId is { } workspace && row.ProjectId is { } project && row.ImageId is { } image &&
            await catalog.AssetAsync(workspace, project, image, token) is { } file)
            return await storage.OpenAsync(file.Key, token) is { } source ? new(source, file.Type) : null;
        var job = await Jobs.AsNoTracking().SingleAsync(value => value.Id == row.JobId, token);
        if (job.AccountId is null && job.SampleImageKey is { } key && await storage.OpenAsync(key, token) is { } sample)
            return new(sample, "application/octet-stream");
        return null;
    }

    public async Task<AiResult> ReportAsync(WorkerCredentials worker, Guid operation, WorkerCompletion result, Stream? image, CancellationToken token)
    {
        if (!Enum.IsDefined(result.Failure) || result.InputTokens is < 0 or > 1_000_000 || result.OutputTokens is < 0 or > 1_000_000 ||
            result.DurationMs is < 0 or > 300_000 || result.Json?.Length > AiContracts.TextLimit ||
            await VerifyWorkerAsync(worker, token) is null ||
            await Lease(worker.Id, operation, result.Lease).AsNoTracking().SingleOrDefaultAsync(token) is not { } submitted)
            return new("Ai.LeaseDenied");
        if (submitted.State == AiOperationState.Succeeded) return new(Job: submitted.JobId);
        if (!await MayAccessAsync(submitted, token)) return new("Ai.LeaseDenied");

        AiFailure failure = result.Failure;
        string? key = null;
        string? type = null;
        AiTextOutput? output = null;
        string? warning = null;
        if (failure == AiFailure.None && submitted.Kind == AiProviderKind.LocalImage)
        {
            if (image is null) return new("Ai.InvalidImage");
            try
            {
                await using var spool = ImportFiles.Temporary();
                await ImportFiles.CopyAsync(image, spool, AiContracts.ImageLimit, token);
                (type, _) = ImportFiles.ReadImage(spool, new(config));
                var options = Read<AiSnapshot>(submitted.Snapshot).Image!;
                var expected = options.Format switch { AiImageFormat.Png => "image/png", AiImageFormat.Jpeg => "image/jpeg", _ => "image/webp" };
                spool.Position = 0;
                using (var codec = SKCodec.Create(new SKManagedStream(spool, false)))
                {
                    if (type != expected || codec?.Info.Width != options.Size || codec.Info.Height != options.Size)
                        failure = AiFailure.InvalidImage;
                }
                if (failure == AiFailure.None)
                {
                    spool.Position = 0;
                    key = Key();
                    await storage.PutAsync(key, spool, token);
                    if (submitted.Service == Rawnaq.Domain.Billing.BillingService.BackgroundRemoval) warning = "Ai.BackgroundReview";
                }
            }
            catch (Exception error) when (error is IntakeException or InvalidDataException or IOException or UnauthorizedAccessException)
            {
                failure = error is IntakeException or InvalidDataException ? AiFailure.InvalidImage : AiFailure.Unavailable;
                key = null;
            }
        }
        else if (failure == AiFailure.None && submitted.Facts is { } facts)
        {
            output = AiContracts.ValidateOutput(result.Json, submitted.Service, Read<ProductFacts>(facts));
            if (output is null) failure = AiFailure.InvalidOutput;
        }
        else if (failure == AiFailure.None) failure = AiFailure.InvalidOutput;

        var attached = false;
        var outcome = await WriteAsync<AiResult>(async () =>
        {
            if (await VerifyWorkerAsync(worker, token) is null ||
                await Lease(worker.Id, operation, result.Lease).SingleOrDefaultAsync(token) is not { } row)
                return new("Ai.LeaseDenied");
            if (row.State == AiOperationState.Succeeded) return new(Job: row.JobId);
            if (!await MayAccessAsync(row, token)) return new("Ai.LeaseDenied");
            var job = await Jobs.FindAsync([row.JobId], token) ?? throw new InvalidOperationException("Missing processing job.");
            var attempt = await Attempts.FindAsync([result.Lease], token);
            attempt!.EndedUtc = Now;
            attempt.DurationMs = result.DurationMs ?? Math.Min(300_000, (int)(Now - attempt.StartedUtc).TotalMilliseconds);
            attempt.InputTokens = result.InputTokens;
            attempt.OutputTokens = result.OutputTokens;
            SettleMeter(attempt, Read<AiSnapshot>(row.Snapshot));
            attempt.Error = failure;
            if (failure == AiFailure.None)
            {
                row.State = AiOperationState.Succeeded;
                row.ResultKey = key;
                row.ResultType = type;
                row.ResultJson = output is null ? null : Json(output);
                StoreSampleResponse(row, Read<AiSnapshot>(row.Snapshot), output, attempt);
                row.ImageWarning = warning;
                attached = key is not null;
            }
            else if (!await NextRouteAsync(row, job, failure, token)) Fail(row, failure, job.State == AiJobState.Cancelling);
            row.LeaseUntilUtc = null;
            await database.SaveChangesAsync(token);
            await FinishAsync(job, token);
            return new(Job: row.JobId);
        }, token);
        if (key is not null && !attached) await storage.DeleteAsync(key, token);
        return outcome;
    }

    private void Fail(AiOperation row, AiFailure error, bool cancelling)
    {
        var limit = Read<AiSnapshot>(row.Snapshot).Provider.Retries;
        row.Error = error;
        row.State = !cancelling && !AiContracts.External(row.Kind) && row.Attempts - Read<AiSnapshot>(row.Snapshot).RouteStart <= limit &&
            error is AiFailure.Interrupted or AiFailure.TimedOut or AiFailure.Unavailable or AiFailure.Quota
            ? AiOperationState.Pending : AiOperationState.Failed;
        if (row.State == AiOperationState.Pending)
            row.AvailableUtc = error == AiFailure.Quota ? Now.Date.AddDays(1) : Now.AddSeconds(15 * Math.Max(1, row.Attempts));
    }

    private async Task RecoverExpiredAsync(CancellationToken token, long? workspace = null, long? project = null, bool externalOnly = false)
    {
        var now = Now;
        var expired = await Operations.Where(row => row.State == AiOperationState.Running &&
            (!externalOnly || row.Kind >= AiProviderKind.Gemini) &&
            (workspace == null || row.AccountId == workspace && row.ProjectId == project && row.Model == AiContracts.SegmentationModel) &&
            (row.LeaseUntilUtc <= now || row.WorkerId != null && !Workers.Any(worker => worker.Id == row.WorkerId && worker.Active)))
            .OrderBy(row => row.LeaseUntilUtc).Take(64).ToListAsync(token);
        if (expired.Count == 0) return;
        foreach (var row in expired)
        {
            var attempt = await Attempts.FindAsync([row.LeaseId!.Value], token);
            attempt!.EndedUtc = now;
            attempt.Error = row.Kind >= AiProviderKind.Gemini ? AiFailure.Uncertain : AiFailure.Interrupted;
            var job = (await Jobs.FindAsync([row.JobId], token))!;
            if (!await NextRouteAsync(row, job, attempt.Error, token)) Fail(row, attempt.Error, job.State == AiJobState.Cancelling);
            row.LeaseUntilUtc = null;
        }
        await database.SaveChangesAsync(token);
        foreach (var id in expired.Select(row => row.JobId).Distinct())
            await FinishAsync((await Jobs.FindAsync([id], token))!, token);
    }
}
