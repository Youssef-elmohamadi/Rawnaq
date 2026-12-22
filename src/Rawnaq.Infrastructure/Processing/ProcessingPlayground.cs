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
        var routes = (await LocalRoutesAsync(input.Service, token)).Where(route => selected.Contains(route.Id)).ToArray();
        if (routes.Length != selected.Length)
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

        var jobResult = await WriteAsync<AiResult>(async () =>
        {
            if (await ManageAsync(token) != actor) return new("Ai.Reverify");
            var now = Now;
            if (await Jobs.CountAsync(row => row.ActorId == actor && row.AccountId == null && row.CreatedUtc >= now.AddMinutes(-1), token) >= 3 ||
                await Jobs.CountAsync(row => row.ActorId == actor && row.AccountId == null && row.CreatedUtc >= now.Date, token) >= 24)
                return new("Ai.PlaygroundLimit");
            routes = (await LocalRoutesAsync(input.Service, token)).Where(route => selected.Contains(route.Id)).ToArray();
            if (routes.Length != selected.Length)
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
                Operations.Add(CreateWork(job, route, input.Service, prompt, null, null, imageService ? null : sample,
                    imageService ? options : null));
            }
            await database.SaveChangesAsync(token);
            await FinishAsync(job, token);
            Audit(actor, "AiPlaygroundJob", 0, "AiPlaygroundQueued");
            return new(Job: job.Id);
        }, token);
        if (!jobResult.Success && asset is not null) await storage.DeleteAsync(asset, token);
        return new(jobResult, []);
    }
}
