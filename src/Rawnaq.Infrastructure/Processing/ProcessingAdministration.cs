using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Processing;
using Rawnaq.Domain.Billing;
using Rawnaq.Domain.Processing;

namespace Rawnaq.Infrastructure.Processing;

internal sealed partial class ProcessingService
{
    private async Task<long?> ManageAsync(CancellationToken token) => await CanReadAsync(token)
        ? await staff.AuthorizedActorAsync([PlatformAccess.ManageAi], token, recent: true) : null;
    private Task<bool> CanReadAsync(CancellationToken token) => staff.AllowsAsync(PlatformAccess.ReadAi, token);
    private static int Skip(int page) => (Math.Clamp(page, 1, 10000) - 1) * PageSize;

    public async Task<IReadOnlyList<AiProviderView>?> ProvidersAsync(CancellationToken token) =>
        await CanReadAsync(token) ? (await Providers.AsNoTracking().OrderBy(row => row.Id).Take(100).ToListAsync(token))
            .Select(row => new AiProviderView(row.Id, Document(row).Public)).OrderBy(row => row.Settings.Priority).ToArray() : null;

    public Task<AiResult> SaveProviderAsync(long? id, AiProviderSettings settings, CancellationToken token) => WriteAsync<AiResult>(async () =>
    {
        if (await ManageAsync(token) is not { } actor) return new("Ai.Reverify");
        if (string.IsNullOrWhiteSpace(settings.Name) || settings.Name.Length > 120 || settings.Name.Any(char.IsControl))
            return new("Ai.InvalidSettings", Field: "Name");
        if (!Enum.IsDefined(settings.Kind) || !AiContracts.ModelIdentifier(settings.Model) ||
            settings.Kind == AiProviderKind.LocalImage && !AiContracts.ImageRoute(settings) ||
            settings.Kind == AiProviderKind.Ollama && !AiContracts.LocalModel(settings.Model))
            return new("Ai.InvalidSettings", Field: "Model");
        if (settings.Services is not { Length: > 0 and <= 20 } || settings.Services.Any(service => !AiContracts.Supports(settings.Kind, service)))
            return new("Ai.InvalidSettings", Field: "Services");
        if (settings.Priority is < 0 or > 1000 || settings.TimeoutSeconds is < 5 or > 240 || settings.Retries is < 0 or > 4 ||
            settings.Concurrency is < 1 or > 32 || settings.DailyLimit is < 1 or > 10_000 ||
            settings.Environment is not ("All" or "Development" or "Staging" or "Production" or "Testing"))
            return new("Ai.InvalidSettings");
        if (settings.EstimatedCost is < 0 or > 1000 || settings.EstimatedCost.HasValue &&
            (settings.Currency is not { Length: 3 } || !settings.Currency.All(char.IsAsciiLetter)))
            return new("Ai.InvalidSettings", Field: "EstimatedCost");
        if (AiContracts.External(settings.Kind))
            return new("Ai.ExternalDisabled", Field: "Model");

        var row = id is { } key ? await Providers.FindAsync([key], token) : null;
        if (id.HasValue && row?.Version != settings.Version) return new("Ai.Conflict");
        if (row is null && await Providers.CountAsync(token) >= 100) return new("Ai.OperationLimit");
        if (row is null) { row = new(); Providers.Add(row); }
        var document = id.HasValue ? Document(row) : new ProviderDocument(settings);
        if (AiContracts.External(document.Public.Kind) || document.Public.Kind != settings.Kind || document.Public.Policy.Archived) return new("Ai.ExternalDisabled");
        if (!ValidLimits(settings) || settings.Policy.Archived || settings.Policy.BaseUrl != null ||
            settings.Policy.Organization != null || settings.Policy.Allowed != null ||
            id.HasValue && CurrencyChanged(document.Public, settings)) return new("Ai.InvalidSettings");
        document.Public = settings with { Name = settings.Name.Trim(), Services = settings.Services.Distinct().ToArray(),
            Currency = settings.Currency?.ToUpperInvariant() };
        Save(row, document);
        await database.SaveChangesAsync(token);
        Audit(actor, "AiProvider", row.Id, "AiProviderSaved");
        return new(Id: row.Id);
    }, token);

    public async Task<IReadOnlyList<PromptView>?> PromptsAsync(BillingService? service, int page, CancellationToken token)
    {
        if (!await CanReadAsync(token)) return null;
        var rows = Prompts.AsNoTracking();
        if (service is { } selected) rows = rows.Where(row => row.Service == selected);
        return await rows.OrderByDescending(row => row.Active).ThenByDescending(row => row.Id).Skip(Skip(page)).Take(PageSize)
            .Select(row => new PromptView(row.Id, row.Service, row.Version, row.Template, row.Active, row.CreatedUtc)).ToListAsync(token);
    }

    public Task<AiResult> SavePromptAsync(BillingService service, string? template, int expectedVersion, CancellationToken token) => WriteAsync<AiResult>(async () =>
    {
        if (await ManageAsync(token) is not { } actor) return new("Ai.Reverify");
        if (!AiContracts.Supports(AiProviderKind.Ollama, service) || !AiContracts.ValidateTemplate(template))
            return new("Ai.InvalidPrompt", Field: "Template");
        var previous = await Prompts.Where(row => row.Service == service).MaxAsync(row => (int?)row.Version, token) ?? 0;
        if (previous != expectedVersion) return new("Ai.Conflict");
        var prompt = new AiPromptRecord { Service = service, Version = previous + 1, Template = template!.Trim(),
            ActorId = actor, CreatedUtc = Now };
        Prompts.Add(prompt);
        await database.SaveChangesAsync(token);
        Audit(actor, "AiPrompt", prompt.Id, "AiPromptSaved");
        return new(Id: prompt.Id);
    }, token);

    public Task<AiResult> ActivatePromptAsync(long version, CancellationToken token) => WriteAsync<AiResult>(async () =>
    {
        if (await ManageAsync(token) is not { } actor) return new("Ai.Reverify");
        var row = await Prompts.FindAsync([version], token);
        if (row is null) return new("Ai.Missing");
        await Prompts.Where(item => item.Service == row.Service && item.Active && item.Id != row.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.Active, false), token);
        row.Active = true;
        Audit(actor, "AiPrompt", row.Id, "AiPromptActivated");
        return new(Id: row.Id);
    }, token);

    public async Task<string?> PreviewPromptAsync(long? id, BillingService service, string language, CancellationToken token)
    {
        if (!await CanReadAsync(token)) return null;
        var prompt = id is { } version ? await Prompts.AsNoTracking().Where(row => row.Id == version)
            .Select(row => row.Template).SingleOrDefaultAsync(token) : AiContracts.TemplateFor(service);
        return prompt is null ? null : AiContracts.ResolveTemplate(prompt, GeminiDemoAdapter.Sample(language == "ar" ? "ar" : "en"));
    }

    public async Task<IReadOnlyList<WorkerView>?> WorkersAsync(CancellationToken token) =>
        await CanReadAsync(token) ? await WorkersCoreAsync(token) : null;

    public Task<AiResult> SaveWorkerAsync(Guid? id, WorkerSettings settings, string? digest, CancellationToken token) => WriteAsync<AiResult>(async () =>
    {
        if (await ManageAsync(token) is not { } actor) return new("Ai.Reverify");
        if (string.IsNullOrWhiteSpace(settings.Name) || settings.Name.Length > 120 || settings.Name.Any(char.IsControl))
            return new("Ai.InvalidSettings", Field: "Name");
        if (!settings.Images && !settings.Text) return new("Ai.InvalidSettings");
        if ((!id.HasValue || !string.IsNullOrEmpty(digest)) && !AiContracts.Hash(digest))
            return new("Ai.InvalidWorkerHash", Field: "Digest");
        var row = id is { } key ? await Workers.FindAsync([key], token) : null;
        if (id.HasValue && row?.Version != settings.Version) return new("Ai.Conflict");
        if (row is null && await Workers.CountAsync(token) >= 100) return new("Ai.OperationLimit");
        if (row is null) { row = new() { Id = Guid.NewGuid() }; Workers.Add(row); }
        if (digest is not null) row.SecretHash = digest;
        row.Name = settings.Name.Trim();
        row.Active = settings.Active;
        row.Images = settings.Images;
        row.Text = settings.Text;
        row.Version = Guid.NewGuid();
        if (!settings.Active || digest is not null)
        {
            row.SeenUtc = null;
            row.ImageReady = false;
            row.Models = "[]";
            await Operations.Where(item => item.WorkerId == row.Id && item.State == AiOperationState.Running)
                .ExecuteUpdateAsync(set => set.SetProperty(item => item.LeaseUntilUtc, Now), token);
        }
        Audit(actor, "AiWorker", 0, "AiWorkerSaved");
        return new(Job: row.Id);
    }, token);

    public async Task<IReadOnlyList<ProcessingJobView>?> JobsAsync(int page, CancellationToken token)
    {
        if (!await CanReadAsync(token)) return null;
        var rows = await Jobs.AsNoTracking().OrderByDescending(row => row.CreatedUtc).ThenBy(row => row.Id)
            .Skip(Skip(page)).Take(PageSize).ToListAsync(token);
        var result = new List<ProcessingJobView>(rows.Count);
        foreach (var row in rows) result.Add(await JobViewAsync(row, 1, false, token, includeOperations: false));
        return result;
    }

    public async Task<ProcessingJobView?> JobAsync(Guid id, int page, CancellationToken token)
    {
        if (!await CanReadAsync(token)) return null;
        var row = await Jobs.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, token);
        if (row is null) return null;
        if (row.AccountId is not null) return await JobViewAsync(row, page, false, token, includeOperations: false);
        return await ManageAsync(token) == row.ActorId ? await JobViewAsync(row, page, false, token) : null;
    }

    public async Task<IReadOnlyList<ProcessingUsage>?> UsageAsync(CancellationToken token, long? provider = null)
    {
        if (!await CanReadAsync(token)) return null;
        var since = Now.AddDays(-30);
        var usage = await (from attempt in Attempts
                          join item in Operations on attempt.OperationId equals item.Id
                          where attempt.StartedUtc >= since && (provider == null || attempt.ProviderId == provider)
                          group attempt by new { attempt.ProviderId, Model = attempt.Model ?? item.Model, item.Service, attempt.Currency, attempt.CostKind } into groupRows
                          orderby groupRows.Count() descending, groupRows.Key.ProviderId
                          select new { groupRows.Key, Count = groupRows.Count(), Successes = groupRows.Count(a => a.EndedUtc != null && a.Error == AiFailure.None), Failures = groupRows.Count(row => row.Error != AiFailure.None),
                              In = groupRows.Sum(row => (long?)row.InputTokens), InMeasured = groupRows.Count(row => row.InputTokens != null),
                              Out = groupRows.Sum(row => (long?)row.OutputTokens), OutMeasured = groupRows.Count(row => row.OutputTokens != null),
                              Images = groupRows.Sum(row => row.Images), Duration = groupRows.Sum(row => (long?)row.DurationMs),
                              DurationMeasured = groupRows.Count(row => row.DurationMs != null),
                              Credits = groupRows.Sum(row => row.MerchantCredits), Cost = groupRows.Sum(row => row.ProviderCost) })
            .Take(100).ToListAsync(token);
        var providers = (await Providers.AsNoTracking().ToListAsync(token)).ToDictionary(row => row.Id, row => Document(row).Public.Name);
        return usage.Select(row => new ProcessingUsage(row.Key.ProviderId, providers[row.Key.ProviderId], row.Key.Model, row.Key.Service,
            row.Count, row.Failures, row.InMeasured == 0 ? null : row.In, row.OutMeasured == 0 ? null : row.Out, row.Images,
            row.DurationMeasured == 0 ? null : row.Duration, row.Credits, row.Key.CostKind == AiCostKind.Unknown ? null : row.Cost,
            row.Key.Currency, row.Key.CostKind, row.Successes,
            row.DurationMeasured == 0 ? null : (double?)row.Duration / row.DurationMeasured)).ToArray();
    }

    public async Task<IReadOnlyList<ProcessingError>?> ErrorsAsync(int page, CancellationToken token, long? provider = null)
    {
        if (!await CanReadAsync(token)) return null;
        return await (from attempt in Attempts
                      join row in Operations on attempt.OperationId equals row.Id
                      where (provider == null || attempt.ProviderId == provider) && attempt.EndedUtc != null && attempt.Error != AiFailure.None
                      orderby attempt.EndedUtc descending, attempt.Id
                      select new ProcessingError(row.Id, row.JobId, row.AccountId, row.ProjectId, row.ProductId, attempt.ProviderId,
                          attempt.Model ?? row.Model, row.Service, attempt.Error, attempt.EndedUtc!.Value)).Skip(Skip(page)).Take(PageSize).ToListAsync(token);
    }

    public async Task<AiFile?> PlaygroundImageAsync(Guid operation, CancellationToken token)
    {
        if (await ManageAsync(token) is not { } actor) return null;
        var row = await Operations.AsNoTracking().SingleOrDefaultAsync(item => item.Id == operation && item.AccountId == null &&
            item.State == AiOperationState.Succeeded && Jobs.Any(job => job.Id == item.JobId && job.ActorId == actor), token);
        return await ResultFileAsync(row, token);
    }
}
