using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Rawnaq.Application.Processing;
using Rawnaq.Domain.Billing;
using Rawnaq.Domain.Processing;

namespace Rawnaq.Infrastructure.Processing;

internal sealed class GeminiHealth(TimeProvider clock)
{
    private long lastTick;
    internal bool Online => Interlocked.Read(ref lastTick) > clock.GetUtcNow().AddMinutes(-1).Ticks;
    internal void Observe() => Interlocked.Exchange(ref lastTick, clock.GetUtcNow().Ticks);
}

// No in-memory job queue. Every IIS process may poll. Admission is fenced by AiQueueGate.
internal sealed class GeminiDispatcher(IServiceScopeFactory scopes, ILogger<GeminiDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = 5;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<ProcessingService>();
                if (!service.HasDatabase) return;
                if (await service.DispatchAsync(stoppingToken)) delay = 1;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception error)
            {
                // Never log transport exceptions, credentials or payloads. An expired lease is terminal.
                logger.LogWarning("External AI dispatch paused after {FailureType}", error.GetType().Name);
                delay = 30;
            }
            await Task.Delay(TimeSpan.FromSeconds(delay), stoppingToken);
        }
    }
}

internal sealed partial class ProcessingService
{
    internal bool HasDatabase => !string.IsNullOrWhiteSpace(database.Database.GetConnectionString());


    private async Task<bool> QuotaAsync(long id, ProviderDocument doc, int limit, CancellationToken token)
    {
        var now = Now;
        return doc.BackoffUntil > now ||
            await Attempts.CountAsync(a => a.ProviderId == id && a.StartedUtc >= now.Date, token) >= Math.Min(limit, doc.Public.DailyLimit) ||
            await Attempts.CountAsync(a => a.ProviderId == id && a.StartedUtc >= now.AddMinutes(-1), token) >= doc.Public.Policy.Rpm;
    }

    private void BeginExternal(AiJob job, AiOperation row, ProviderDocument doc)
    {
        job.State = AiJobState.Running;
        row.State = AiOperationState.Running;
        row.LeaseId = Guid.NewGuid();
        row.LeaseUntilUtc = Now.AddSeconds(Read<AiSnapshot>(row.Snapshot).Provider.TimeoutSeconds + 60);
        row.Attempts++;
        row.Error = AiFailure.None;
        var attempt = new AiAttempt { Id = row.LeaseId.Value, OperationId = row.Id, ProviderId = row.ProviderId,
            ActorId = job.ActorId, StartedUtc = Now, CostKind = AiCostKind.Unknown };
        ReserveAttempt(attempt, row, doc.Public);
        Attempts.Add(attempt);
    }

    public Task<AiResult> TestAsync(long id, Guid version, string? model, bool confirmed, CancellationToken token) =>
        ProbeAsync(id, version, model, confirmed, false, token);

    public Task<AiResult> TestImageAsync(long id, Guid version, string model, bool confirmed, CancellationToken token) =>
        ProbeAsync(id, version, model, confirmed, true, token);

    public Task<AiResult> TestBasicAsync(long id, Guid version, string model, bool confirmed, CancellationToken token) =>
        ProbeAsync(id, version, model, confirmed, false, token, basic: true);

    private async Task<AiResult> ProbeAsync(long id, Guid version, string? model, bool confirmed, bool image, CancellationToken token, bool basic = false)
    {
        var start = await WriteAsync<AiResult>(async () =>
        {
            if (await ManageAsync(token) is not { } actor) return new("Ai.Reverify");
            if (!confirmed) return new("Ai.FreeRequired", Field: "confirmed");
            if (!health.Online) return new("Ai.ExecutorOffline");
            var provider = await Providers.SingleOrDefaultAsync(r => r.Id == id, token);
            if (provider?.Version != version) return new("Ai.Conflict");
            var doc = Document(provider);
            var slot = doc.Draft ?? doc.Live;
            if (doc.Public.Policy.Archived || basic && doc.Public.Kind != AiProviderKind.Gemini || image && doc.Public.Kind != AiProviderKind.OpenAI) return new("Ai.InvalidSettings");
            if (CatalogProblem(id, doc, slot) is { } problem) return new(problem);
            if (model is null || !slot!.Models.Any(m => m.Id == model && m.Candidate))
                return new("Ai.Failure.ModelUnavailable", Field: "model");
            if (await QuotaAsync(id, doc, doc.Public.DailyLimit, token)) return new("Ai.Failure.Quota");
            if (await Operations.AnyAsync(o => o.ProviderId == id && o.State == AiOperationState.Running, token) ||
                await Jobs.CountAsync(j => j.ActorId == actor && j.AccountId == null && j.CreatedUtc >= Now.AddMinutes(-1), token) >= 3 ||
                await Jobs.CountAsync(j => j.ActorId == actor && j.AccountId == null && j.CreatedUtc >= Now.Date, token) >= 24)
                return new("Ai.PlaygroundLimit");
            var job = new AiJob { Id = Guid.NewGuid(), ActorId = actor, CreatedUtc = Now };
            var route = new AiProviderView(id, doc.Public with { Model = model }, slot.Version,
                slot.Models.Single(m => m.Id == model).Version);
            var row = image ? CreateWork(job, route, BillingService.BackgroundGeneration, null, null, null, null, new()) :
                CreateWork(job, route, BillingService.ProductTitle, null, null, null,
                GeminiAdapter.PublicFields(GeminiDemoAdapter.Sample("en")), null);
            var probeLimit = doc.Public.Kind == AiProviderKind.Gemini
                ? GeminiAdapter.ProbeLimit(model, basic, slot.Models.Single(m => m.Id == model)) : 512;
            row.Snapshot = Json(Read<AiSnapshot>(row.Snapshot) with { Basic = basic, MaxOutput = probeLimit });
            if (await LimitedAsync(row, doc, token)) return new("Ai.Limited");
            Jobs.Add(job);
            Operations.Add(row);
            BeginExternal(job, row, doc);
            var checks = basic ? slot.BasicChecks : slot.Checks;
            checks[model] = new(model, Now, AiFailure.ProbePending, 0, null, null, null,
                Details: new(Basic: basic, Correlation: row.Id));
            Save(provider, doc);
            Audit(actor, "AiProvider", id, "AiProbe");
            return new(Job: row.Id, Id: id);
        }, token);
        if (!start.Success) return start;
        return await ExecuteExternalAsync(start.Job!.Value, token);
    }

    internal async Task<bool> DispatchAsync(CancellationToken token)
    {
        var now = Now;
        if (!await Operations.AnyAsync(o => o.Kind >= AiProviderKind.Gemini &&
            (o.State == AiOperationState.Running && o.LeaseUntilUtc <= now ||
             o.State == AiOperationState.Pending && o.AvailableUtc <= now), token))
        {
            health.Observe();
            return false;
        }
        var selected = await WriteAsync<Guid?>(async () =>
        {
            await RecoverExpiredAsync(token, externalOnly: true);
            var row = await Operations.Where(o => o.Kind >= AiProviderKind.Gemini && o.State == AiOperationState.Pending &&
                    o.AvailableUtc <= now)
                .OrderBy(o => o.AvailableUtc).ThenBy(o => o.Id).FirstOrDefaultAsync(token);
            if (row is null) return null;
            var job = await Jobs.SingleAsync(j => j.Id == row.JobId, token);
            var doc = Document(await Providers.AsNoTracking().SingleAsync(p => p.Id == row.ProviderId, token));
            var snapshot = Read<AiSnapshot>(row.Snapshot);
            AiFailure? failure = null;
            if (job.State == AiJobState.Cancelling || (job.AccountId is long workspace ?
                !await AllowedAsync(workspace, job.ActorId, token) : !snapshot.Playground || job.CreatedUtc < now.AddMinutes(-5) ||
                !await staff.CanRunAiSampleAsync(job.ActorId, token)))
                failure = AiFailure.AccessRevoked;
            else if (!await MayGenerateAsync(row, doc, snapshot, false, token)) failure = AiFailure.Unavailable;
            else if (await Operations.CountAsync(o => o.ProviderId == row.ProviderId && o.State == AiOperationState.Running, token) >=
                Math.Min(doc.Public.Concurrency, snapshot.Provider.Concurrency))
            {
                row.AvailableUtc = now.AddSeconds(2);
                return null;
            }
            else if (await LimitedAsync(row, doc, token))
            {
                if (await NextRouteAsync(row, job, AiFailure.Quota, token)) return null;
                failure = AiFailure.Quota;
            }
            if (failure.HasValue)
            {
                row.Error = failure.Value;
                row.State = AiOperationState.Failed;
                await database.SaveChangesAsync(token);
                await FinishAsync(job, token);
                return null;
            }
            BeginExternal(job, row, doc);
            if (job.AccountId.HasValue)
                (await catalog.ProjectAsync(job.AccountId.Value, job.ProjectId!.Value, token))!.RunProcessing(now);
            return row.Id;
        }, token);
        health.Observe();
        if (selected is null) return false;
        await ExecuteExternalAsync(selected.Value, token);
        return true;
    }

    private async Task<bool> MayGenerateAsync(AiOperation row, ProviderDocument doc, AiSnapshot snapshot, bool test, CancellationToken token)
    {
        var slot = test ? doc.Draft ?? doc.Live : doc.Live;
        if (slot is null || slot.Version != snapshot.Credential ||
            !slot.Models.Any(m => m.Id == row.Model && m.Candidate && m.Version == snapshot.ModelVersion)) return false;
        if (test) return CatalogProblem(row.ProviderId, doc, slot) == null;
        if (!doc.Public.Active || doc.Public.Policy.Archived || doc.Public.Policy.Allowed?.Contains(row.Service) == false ||
            VerifiedModel(row.ProviderId, doc, slot, row.Model) != null ||
            slot.Checks[row.Model].Image != AiContracts.IsImage(row.Service)) return false;
        if (snapshot.Playground) return true;
        // Switching to a different model keeps the accepted snapshot. Explicitly stopping
        // a service blocks outstanding dispatches as well as new reservations.
        var table = Document(await Providers.AsNoTracking().OrderBy(r => r.Id).FirstAsync(token)).Routing;
        return table?.Pins.GetValueOrDefault(row.Service) != "off";
    }

    private async Task<AiResult> ExecuteExternalAsync(Guid operation, CancellationToken token)
    {
        database.ChangeTracker.Clear();
        var row = await Operations.AsNoTracking().SingleAsync(o => o.Id == operation, token);
        var snapshot = Read<AiSnapshot>(row.Snapshot);
        var test = row.AccountId == null && !snapshot.Playground;
        var doc = Document(await Providers.AsNoTracking().SingleAsync(p => p.Id == row.ProviderId, token));
        var slot = test ? doc.Draft ?? doc.Live : doc.Live;
        var allowed = row.State == AiOperationState.Running && row.LeaseUntilUtc > Now &&
            await MayGenerateAsync(row, doc, snapshot, test, token) &&
            (test ? row.Service == BillingService.BackgroundGeneration && row.ImageId == null ||
                row.Service == BillingService.ProductTitle && Read<ProductFacts>(row.Facts!) == GeminiAdapter.PublicFields(GeminiDemoAdapter.Sample("en")) &&
                snapshot.PromptTemplate == AiContracts.TemplateFor(BillingService.ProductTitle)
                : await Jobs.AsNoTracking().AnyAsync(j => j.Id == row.JobId && j.State == AiJobState.Running, token));
        var result = allowed && OpenKey(row.ProviderId, doc, slot) is { } key
            ? await RunProviderAsync(row, doc, snapshot, key, test, token)
            : new AiExecution(null, AiFailure.AccessRevoked, null, null, 0);
        if (result.Image != null && !test)
        {
            try
            {
                row.ResultKey = Key();
                using var stream = new MemoryStream(result.Image);
                await storage.PutAsync(row.ResultKey, stream, token);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                row.ResultKey = null;
                result = result with { Failure = AiFailure.InvalidImage };
            }
        }
        // The only retry after generation is the fenced DB write. Never re-send uncertain requests.
        using var persist = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        for (var attempt = 0; ; attempt++)
        {
            try { return await CompleteExternalAsync(row, result, persist.Token); }
            catch (Exception e) when (attempt == 0 && e is DbUpdateException or System.Data.Common.DbException)
            {
                database.ChangeTracker.Clear();
                await Task.Delay(250, persist.Token);
            }
        }
    }

    private async Task<AiResult> CompleteExternalAsync(AiOperation leased, AiExecution execution, CancellationToken token)
    {
        var stored = await WriteAsync<bool>(async () =>
        {
            var row = await Operations.SingleAsync(o => o.Id == leased.Id, token);
            if (row.LeaseId != leased.LeaseId) return false;
            if (row.State != AiOperationState.Running) return row.State == AiOperationState.Succeeded;
            if (row.LeaseUntilUtc is null || row.LeaseUntilUtc <= Now) return false;
            var attempt = (await Attempts.FindAsync([row.LeaseId!.Value], token))!;
            var job = (await Jobs.FindAsync([row.JobId], token))!;
            var provider = await Providers.SingleAsync(p => p.Id == row.ProviderId, token);
            var doc = Document(provider);
            var snapshot = Read<AiSnapshot>(leased.Snapshot);
            var test = job.AccountId == null && !snapshot.Playground;
            var slot = test ? doc.Draft ?? doc.Live : doc.Live;
            var current = slot != null && slot.Version == snapshot.Credential &&
                slot.Models.Any(m => m.Id == row.Model && m.Candidate && m.Version == snapshot.ModelVersion);
            var output = row.Facts == null ? null : AiContracts.ValidateOutput(execution.Json, row.Service, Read<ProductFacts>(row.Facts!));
            var failure = !snapshot.Basic && execution.Failure == AiFailure.None && output == null && execution.Image == null ? AiFailure.InvalidOutput : execution.Failure;
            attempt.EndedUtc = Now;
            attempt.InputTokens = execution.InputTokens;
            attempt.OutputTokens = execution.OutputTokens;
            attempt.DurationMs = execution.DurationMs;
            var diagnostics = execution.Details is { } d ? d with { Correlation = row.Id } : null;
            snapshot = snapshot with { Diagnostics = diagnostics };
            if (diagnostics != null) row.Snapshot = Json(snapshot);
            SettleMeter(attempt, snapshot, execution.MeasuredUsd);
            attempt.Error = row.Error = failure;
            row.LeaseUntilUtc = null;
            row.State = failure == AiFailure.None ? AiOperationState.Succeeded : AiOperationState.Failed;
            if (failure == AiFailure.None)
            {
                if (output != null) row.ResultJson = Json(output);
                StoreSampleResponse(row, snapshot, output, attempt);
                if (leased.ResultKey != null)
                {
                    row.ResultKey = leased.ResultKey;
                    row.ResultType = "image/png";
                    row.ImageWarning = "Ai.BackgroundReview";
                }
            }
            if (failure is AiFailure.Quota or AiFailure.Unavailable ||
                snapshot.Provider.AllowFallback && failure is (AiFailure.TimedOut or AiFailure.Network or AiFailure.ProviderBusy or AiFailure.GatewayTimeout or AiFailure.Uncertain))
            {
                doc.BackoffUntil = Now.AddMinutes(1);
                Save(provider, doc);
                // Ambiguous POST outcomes open the circuit for subsequent jobs but are never replayed.
                if (!test && job.AccountId != null && failure is (AiFailure.Quota or AiFailure.Unavailable) &&
                    job.State != AiJobState.Cancelling && !await NextRouteAsync(row, job, failure, token) &&
                    row.Attempts - snapshot.RouteStart <= snapshot.Provider.Retries)
                {
                    row.State = AiOperationState.Pending;
                    row.AvailableUtc = doc.BackoffUntil.Value;
                }
            }
            if (current && (test || failure is AiFailure.InvalidKey or AiFailure.Restricted or AiFailure.ModelUnavailable))
            {
                if (failure is AiFailure.InvalidKey or AiFailure.Restricted)
                {
                    slot!.CatalogError = failure;
                    slot.Checks.Clear();
                    slot.BasicChecks.Clear();
                }
                var checks = snapshot.Basic ? slot!.BasicChecks : slot!.Checks;
                checks[row.Model] = new(row.Model, Now, failure, execution.DurationMs, execution.InputTokens,
                    execution.OutputTokens, test ? output?.Text : null, Image: AiContracts.IsImage(row.Service), Details: test ? diagnostics : null);
                Save(provider, doc);
            }
            await database.SaveChangesAsync(token);
            await FinishAsync(job, token);
            return current;
        }, token);
        if (!stored) return new("Ai.Conflict");
        return new(execution.Failure == AiFailure.None ? null : "Ai.Failure." + execution.Failure, Id: leased.ProviderId);
    }
}
