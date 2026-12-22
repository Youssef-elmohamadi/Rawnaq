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
                logger.LogWarning("Gemini dispatch paused after {FailureType}", error.GetType().Name);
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
            await Attempts.CountAsync(a => a.ProviderId == id && a.StartedUtc >= now.AddMinutes(-1), token) >= 6;
    }

    private void BeginExternal(AiJob job, AiOperation row)
    {
        job.State = AiJobState.Running;
        row.State = AiOperationState.Running;
        row.LeaseId = Guid.NewGuid();
        row.LeaseUntilUtc = Now.AddSeconds(60);
        row.Attempts++;
        row.Error = AiFailure.None;
        Attempts.Add(new() { Id = row.LeaseId.Value, OperationId = row.Id, ProviderId = row.ProviderId,
            ActorId = job.ActorId, StartedUtc = Now, CostKind = AiCostKind.Unknown });
    }

    public async Task<AiResult> TestAsync(long id, Guid version, string? model, bool confirmed, CancellationToken token)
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
            if (CatalogProblem(id, doc, slot) is { } problem) return new(problem);
            if (model is null || !slot!.Models.Any(m => m.Id == model && m.Candidate))
                return new("Ai.Failure.ModelUnavailable", Field: "model");
            if (await QuotaAsync(id, doc, doc.Public.DailyLimit, token)) return new("Ai.Failure.Quota");
            if (await Operations.AnyAsync(o => o.ProviderId == id && o.State == AiOperationState.Running, token) ||
                await Jobs.CountAsync(j => j.ActorId == actor && j.AccountId == null && j.CreatedUtc >= Now.AddMinutes(-1), token) >= 3 ||
                await Jobs.CountAsync(j => j.ActorId == actor && j.AccountId == null && j.CreatedUtc >= Now.Date, token) >= 24)
                return new("Ai.PlaygroundLimit");
            var job = new AiJob { Id = Guid.NewGuid(), ActorId = actor, CreatedUtc = Now };
            var route = new AiProviderView(id, doc.Public with { Model = model }, slot.Version);
            var row = CreateWork(job, route, BillingService.ProductTitle, null, null, null,
                GeminiAdapter.PublicFields(GeminiDemoAdapter.Sample("en")), null);
            Jobs.Add(job);
            Operations.Add(row);
            BeginExternal(job, row);
            slot.Checks[model] = new(model, Now, AiFailure.Uncertain, 0, null, null, null);
            Save(provider, doc);
            Audit(actor, "AiProvider", id, "GeminiTestRequested");
            return new(Job: row.Id, Id: id);
        }, token);
        if (!start.Success) return start;
        return await ExecuteExternalAsync(start.Job!.Value, token);
    }

    internal async Task<bool> DispatchAsync(CancellationToken token)
    {
        var now = Now;
        if (!await Operations.AnyAsync(o => o.Kind == AiProviderKind.Gemini &&
            (o.State == AiOperationState.Running && o.LeaseUntilUtc <= now ||
             o.State == AiOperationState.Pending && o.AvailableUtc <= now && o.AccountId != null), token))
        {
            health.Observe();
            return false;
        }
        var selected = await WriteAsync<Guid?>(async () =>
        {
            await RecoverExpiredAsync(token, externalOnly: true);
            var row = await Operations.Where(o => o.Kind == AiProviderKind.Gemini && o.State == AiOperationState.Pending &&
                    o.AvailableUtc <= now && o.AccountId != null &&
                    !Operations.Any(other => other.ProviderId == o.ProviderId && other.State == AiOperationState.Running))
                .OrderBy(o => o.AvailableUtc).ThenBy(o => o.Id).FirstOrDefaultAsync(token);
            if (row is null) return null;
            var job = await Jobs.SingleAsync(j => j.Id == row.JobId, token);
            var doc = Document(await Providers.AsNoTracking().SingleAsync(p => p.Id == row.ProviderId, token));
            var snapshot = Read<AiSnapshot>(row.Snapshot);
            AiFailure? failure = null;
            if (job.State == AiJobState.Cancelling || !await AllowedAsync(job.AccountId!.Value, job.ActorId, token))
                failure = AiFailure.AccessRevoked;
            else if (!doc.Public.Active || snapshot.Credential == null || doc.Live?.Version != snapshot.Credential ||
                VerifiedModel(row.ProviderId, doc, doc.Live, row.Model) != null) failure = AiFailure.Unavailable;
            else if (await QuotaAsync(row.ProviderId, doc, snapshot.Provider.DailyLimit, token))
            {
                row.AvailableUtc = now.AddMinutes(1);
                row.Error = AiFailure.Quota;
                return null;
            }
            if (failure.HasValue)
            {
                row.Error = failure.Value;
                row.State = AiOperationState.Failed;
                await database.SaveChangesAsync(token);
                await FinishAsync(job, token);
                return null;
            }
            BeginExternal(job, row);
            (await catalog.ProjectAsync(job.AccountId!.Value, job.ProjectId!.Value, token))!.RunProcessing(now);
            return row.Id;
        }, token);
        health.Observe();
        if (selected is null) return false;
        await ExecuteExternalAsync(selected.Value, token);
        return true;
    }

    private async Task<AiResult> ExecuteExternalAsync(Guid operation, CancellationToken token)
    {
        database.ChangeTracker.Clear();
        var row = await Operations.AsNoTracking().SingleAsync(o => o.Id == operation, token);
        var snapshot = Read<AiSnapshot>(row.Snapshot);
        var test = row.AccountId == null;
        var doc = Document(await Providers.AsNoTracking().SingleAsync(p => p.Id == row.ProviderId, token));
        var slot = test ? doc.Draft ?? doc.Live : doc.Live;
        var facts = Read<ProductFacts>(row.Facts!);
        var allowed = row.State == AiOperationState.Running && row.LeaseUntilUtc > Now && slot != null &&
            slot.Version == snapshot.Credential && (test || doc.Public.Active && VerifiedModel(row.ProviderId, doc, slot, row.Model) == null);
        var result = allowed && OpenKey(row.ProviderId, doc, slot) is { } key
            ? await gemini.GenerateAsync(key, row.Model, row.Service, facts, snapshot.PromptTemplate!, test, token)
            : new AiExecution(null, AiFailure.Unavailable, null, null, 0);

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
            var attempt = (await Attempts.FindAsync([row.LeaseId!.Value], token))!;
            var job = (await Jobs.FindAsync([row.JobId], token))!;
            var provider = await Providers.SingleAsync(p => p.Id == row.ProviderId, token);
            var doc = Document(provider);
            var test = job.AccountId == null;
            var slot = test ? doc.Draft ?? doc.Live : doc.Live;
            var credential = Read<AiSnapshot>(leased.Snapshot).Credential;
            var output = AiContracts.ValidateOutput(execution.Json, row.Service, Read<ProductFacts>(row.Facts!));
            var failure = execution.Failure == AiFailure.None && output == null ? AiFailure.InvalidOutput : execution.Failure;
            attempt.EndedUtc = Now;
            attempt.InputTokens = execution.InputTokens;
            attempt.OutputTokens = execution.OutputTokens;
            attempt.DurationMs = execution.DurationMs;
            attempt.Error = row.Error = failure;
            row.LeaseUntilUtc = null;
            row.State = failure == AiFailure.None ? AiOperationState.Succeeded : AiOperationState.Failed;
            if (failure == AiFailure.None) row.ResultJson = Json(output);
            if (failure == AiFailure.Quota)
            {
                doc.BackoffUntil = Now.AddMinutes(1);
                if (!test && row.Attempts <= Read<AiSnapshot>(row.Snapshot).Provider.Retries && job.State != AiJobState.Cancelling)
                {
                    row.State = AiOperationState.Pending;
                    row.AvailableUtc = doc.BackoffUntil.Value;
                }
                Save(provider, doc);
            }
            if (slot != null && slot.Version == credential && (test || failure is AiFailure.InvalidKey or AiFailure.Restricted or AiFailure.ModelUnavailable))
            {
                slot.Checks[row.Model] = new(row.Model, Now, failure, execution.DurationMs, execution.InputTokens,
                    execution.OutputTokens, test ? output?.Text : null);
                Save(provider, doc);
            }
            await database.SaveChangesAsync(token);
            await FinishAsync(job, token);
            return slot?.Version == credential;
        }, token);
        if (!stored) return new("Ai.Conflict");
        return new(execution.Failure == AiFailure.None ? null : "Ai.Failure." + execution.Failure, Id: leased.ProviderId);
    }
}
