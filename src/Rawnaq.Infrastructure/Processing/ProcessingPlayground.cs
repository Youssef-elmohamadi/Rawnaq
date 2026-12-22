using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Processing;
using Rawnaq.Domain.Processing;
using Rawnaq.Infrastructure.Projects;

namespace Rawnaq.Infrastructure.Processing;

internal sealed partial class ProcessingService
{
    public async Task<PlaygroundReply> PlaygroundAsync(PlaygroundInput input, Stream? image, CancellationToken token)
    {
        if (await ManageAsync(token) is not { } actor) return new(new("Ai.Reverify"), []);
        if (input.Providers is not { Length: > 0 and <= 3 } || input.Language is not ("ar" or "en") ||
            input.Instructions?.Length > 800 || input.Name?.Length > 240 || input.Description?.Length > 6000)
            return new(new("Ai.InvalidSettings"), []);
        var imageService = AiContracts.IsImage(input.Service);
        var options = input.Image ?? new();
        if (imageService && (image is null || !AiContracts.ImageOptions(options))) return new(new("Ai.InvalidImage"), []);
        var selected = input.Providers.Distinct().ToArray();
        var routes = (await RoutesAsync(input.Service, true, token)).Where(route => selected.Contains(route.Id)).ToArray();
        if (routes.Length != selected.Length || routes.Any(route => route.Settings.Kind == AiProviderKind.Gemini && !input.ApprovedSample))
            return new(new("Ai.ProviderUnavailable"), []);
        if (!input.ApprovedSample && !imageService && string.IsNullOrWhiteSpace(input.Name))
            return new(new("Ai.SampleNameRequired", Field: "Name"), []);
        string? asset = null;
        if (imageService)
        {
            try
            {
                await using var spool = ImportFiles.Temporary();
                await ImportFiles.CopyAsync(image!, spool, AiContracts.ImageLimit, token);
                _ = ImportFiles.ReadImage(spool, new(config));
                spool.Position = 0;
                asset = Key();
                await storage.PutAsync(asset, spool, token);
            }
            catch (Exception error) when (error is IntakeException or InvalidDataException or IOException or UnauthorizedAccessException)
            { return new(new("Ai.InvalidImage"), []); }
        }

        var executions = new List<(Guid Operation, AiProviderSettings Provider)>();
        var jobResult = await WriteAsync<AiResult>(async () =>
        {
            if (await ManageAsync(token) != actor) return new("Ai.Reverify");
            var now = Now;
            if (await Jobs.CountAsync(row => row.ActorId == actor && row.AccountId == null && row.CreatedUtc >= now.AddMinutes(-1), token) >= 3 ||
                await Jobs.CountAsync(row => row.ActorId == actor && row.AccountId == null && row.CreatedUtc >= now.Date, token) >= 24)
                return new("Ai.PlaygroundLimit");
            routes = (await RoutesAsync(input.Service, true, token)).Where(route => selected.Contains(route.Id)).ToArray();
            if (routes.Length != selected.Length || routes.Any(route => route.Settings.Kind == AiProviderKind.Gemini && !input.ApprovedSample))
                return new("Ai.ProviderUnavailable");
            PromptView? prompt = null;
            if (input.Prompt is { } promptId)
            {
                var stored = await Prompts.AsNoTracking().SingleOrDefaultAsync(row => row.Id == promptId && row.Service == input.Service, token);
                if (stored is null) return new("Ai.InvalidPrompt");
                prompt = new(stored.Id, stored.Service, stored.Version, stored.Template, stored.Active, stored.CreatedUtc);
            }
            else
            {
                var stored = await Prompts.AsNoTracking().SingleOrDefaultAsync(row => row.Service == input.Service && row.Active, token);
                if (stored is not null) prompt = new(stored.Id, stored.Service, stored.Version, stored.Template, stored.Active, stored.CreatedUtc);
            }
            var job = new AiJob { Id = Guid.NewGuid(), ActorId = actor, State = AiJobState.Pending, CreatedUtc = now, SampleImageKey = asset };
            Jobs.Add(job);
            var sample = input.ApprovedSample ? GeminiDemoAdapter.Sample(input.Language) :
                AiContracts.Normalize(new(input.Name!, input.Description ?? "", "", "", "", "", "Neutral", input.Language, "", input.Instructions ?? ""));
            foreach (var route in routes)
            {
                var external = route.Settings.Kind == AiProviderKind.Gemini;
                var row = CreateWork(job, route, input.Service, external ? null : prompt, null, null, imageService ? null : sample,
                    imageService ? options : null);
                Operations.Add(row);
                if (!external) continue;
                if (await Attempts.CountAsync(attempt => attempt.ProviderId == route.Id && attempt.StartedUtc >= now.Date, token) >= route.Settings.DailyLimit ||
                    await Operations.CountAsync(item => item.ProviderId == route.Id && item.State == AiOperationState.Running, token) >= route.Settings.Concurrency)
                {
                    row.State = AiOperationState.Failed;
                    row.Error = AiFailure.Quota;
                    continue;
                }
                row.State = AiOperationState.Running;
                row.LeaseId = Guid.NewGuid();
                row.LeaseUntilUtc = now.AddSeconds(25);
                row.Attempts = 1;
                Attempts.Add(new() { Id = row.LeaseId.Value, OperationId = row.Id, ProviderId = route.Id, ActorId = actor,
                    StartedUtc = now, ProviderCost = route.Settings.EstimatedCost, Currency = route.Settings.Currency,
                    CostKind = route.Settings.EstimatedCost.HasValue ? AiCostKind.Estimated : AiCostKind.Unknown });
                executions.Add((row.Id, route.Settings));
                job.State = AiJobState.Running;
            }
            await database.SaveChangesAsync(token);
            await FinishAsync(job, token);
            Audit(actor, "AiPlaygroundJob", 0, "AiPlaygroundQueued");
            return new(Job: job.Id);
        }, token);
        if (!jobResult.Success)
        {
            if (asset is not null) await storage.DeleteAsync(asset, token);
            return new(jobResult, []);
        }
        if (executions.Count == 0) return new(jobResult, []);
        var completed = await Task.WhenAll(executions.Select(async item =>
            (item.Operation, Result: await gemini.GenerateSampleAsync(item.Provider.Model, input.Service, input.Language,
                item.Provider.TimeoutSeconds, token))));
        await WriteAsync(async () =>
        {
            foreach (var value in completed)
            {
                var row = await Operations.FindAsync([value.Operation], token);
                if (row?.State != AiOperationState.Running) continue;
                var attempt = await Attempts.FindAsync([row.LeaseId!.Value], token);
                attempt!.EndedUtc = Now;
                attempt.InputTokens = value.Result.InputTokens;
                attempt.OutputTokens = value.Result.OutputTokens;
                attempt.DurationMs = value.Result.DurationMs;
                attempt.Error = value.Result.Failure;
                row.LeaseUntilUtc = null;
                row.Error = value.Result.Failure;
                row.State = value.Result.Failure == AiFailure.None ? AiOperationState.Succeeded : AiOperationState.Failed;
                var output = AiContracts.ValidateOutput(value.Result.Json, row.Service, GeminiDemoAdapter.Sample(input.Language));
                row.ResultJson = output is null ? null : Json(output);
            }
            await database.SaveChangesAsync(token);
            await FinishAsync((await Jobs.FindAsync([jobResult.Job!.Value], token))!, token);
            return true;
        }, token);
        return new(jobResult, completed.Select(item => item.Result).ToArray());
    }
}
