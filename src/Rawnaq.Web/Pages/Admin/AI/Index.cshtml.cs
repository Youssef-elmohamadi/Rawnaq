using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Processing;
using Rawnaq.Domain.Billing;
using Rawnaq.Domain.Processing;
using Rawnaq.Web.Accounts;
using Rawnaq.Web.Localization;

namespace Rawnaq.Web.Pages.Admin.AI;

[Authorize(Policy = PlatformAccess.ReadAi)]
[EnableRateLimiting(PlatformAccess.AttemptPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(AiContracts.ImageLimit + 1024 * 1024)]
public sealed class IndexModel(IProcessingAdministration ai, IPlatformStaffAccess platform, UiText text) : PageModel
{
    public static string[] Sections { get; } = ["providers", "models", "routing", "prompts", "jobs", "workers", "usage", "playground", "errors"];
    public string Area { get; private set; } = "providers";
    public IReadOnlyList<AiProviderView> Providers { get; private set; } = [];
    public IReadOnlyList<PromptView> Prompts { get; private set; } = [];
    public IReadOnlyList<WorkerView> Workers { get; private set; } = [];
    public IReadOnlyList<ProcessingJobView> Jobs { get; private set; } = [];
    public IReadOnlyList<ProcessingUsage> Usage { get; private set; } = [];
    public IReadOnlyList<ProcessingError> Errors { get; private set; } = [];
    public ProcessingJobView? Job { get; private set; }
    public AiProviderView? Provider { get; private set; }
    public WorkerView? Worker { get; private set; }
    public BillingService Service { get; private set; } = BillingService.ProductTitle;
    public string? Preview { get; private set; }
    public PlaygroundInput? Sample { get; private set; }
    public bool Manage { get; private set; }
    public bool Verified { get; private set; }
    public int PageNumber { get; private set; } = 1;
    public string Culture => CultureInfo.CurrentUICulture.Name;
    [TempData] public string? AiNotice { get; set; }

    public async Task<IActionResult> OnGetAsync([FromRoute(Name = "panel")] string? area, long? id, Guid? worker, Guid? job, BillingService? service,
        long? preview, int p, CancellationToken token)
    {
        await LoadAsync(area, id, worker, job, service, p, token);
        if (preview.HasValue && Area == "prompts") Preview = await ai.PreviewPromptAsync(preview, Service,
            Culture.StartsWith("ar", StringComparison.Ordinal) ? "ar" : "en", token);
        return Page();
    }

    public async Task<IActionResult> OnPostVerifyAsync([FromRoute(Name = "panel")] string? area, string? password, string? code, CancellationToken token)
    {
        if (!await platform.AllowsAsync(PlatformAccess.ManageAi, token)) return Forbid();
        ModelState.CheckProof("verify", password, code, true, text);
        if (ModelState.IsValid)
        {
            var result = await platform.ReauthenticateAiAsync(password ?? "", code ?? "", token);
            if (result == PlatformAccessResult.Success) return RedirectToPage(new { panel = area, culture = Culture });
            if (result == PlatformAccessResult.Forbidden) return Forbid();
            ModelState.AddModelError("", text[$"Platform.Result.{result}"]);
        }
        await LoadAsync(area, null, null, null, null, 1, token);
        return Page();
    }

    public async Task<IActionResult> OnPostProviderAsync([FromRoute(Name = "panel")] string? area, long? id, [Bind(Prefix = "Provider")] AiProviderSettings provider,
        [FromForm(Name = "Provider.EstimatedCost")] string? cost, CancellationToken token)
    {
        if (!await platform.AllowsAsync(PlatformAccess.ManageAi, token)) return Forbid();
        const string field = "Provider.EstimatedCost";
        ModelState.ClearValidationState(field);
        if (string.IsNullOrWhiteSpace(cost))
        {
            ModelState.MarkFieldValid(field);
            provider = provider with { EstimatedCost = null };
        }
        else if (decimal.TryParse(cost, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount))
        {
            ModelState.MarkFieldValid(field);
            provider = provider with { EstimatedCost = amount };
        }
        else ModelState.AddModelError(field, text["Ai.InvalidSettings"]);
        var outcome = ModelState.IsValid ? await ai.SaveProviderAsync(id, provider, token) : new("Ai.InvalidSettings");
        return await CompleteAsync(area, outcome, "Provider.", id, null, null, token);
    }

    public async Task<IActionResult> OnPostWorkerAsync(Guid? worker, [Bind(Prefix = "Worker")] WorkerSettings input, string? digest, CancellationToken token)
    {
        if (!await platform.AllowsAsync(PlatformAccess.ManageAi, token)) return Forbid();
        var outcome = ModelState.IsValid ? await ai.SaveWorkerAsync(worker, input, digest?.Trim(), token) : new("Ai.InvalidSettings");
        return await CompleteAsync("workers", outcome, "Worker.", null, outcome.Job ?? worker, null, token);
    }

    public async Task<IActionResult> OnPostPromptAsync(BillingService service, string? template, int expectedVersion, CancellationToken token)
    {
        if (!await platform.AllowsAsync(PlatformAccess.ManageAi, token)) return Forbid();
        var outcome = ModelState.IsValid ? await ai.SavePromptAsync(service, template, expectedVersion, token) : new("Ai.InvalidPrompt");
        return await CompleteAsync("prompts", outcome, "", null, null, service, token);
    }

    public async Task<IActionResult> OnPostActivateAsync(long id, BillingService service, CancellationToken token)
    {
        if (!await platform.AllowsAsync(PlatformAccess.ManageAi, token)) return Forbid();
        var outcome = ModelState.IsValid ? await ai.ActivatePromptAsync(id, token) : new("Ai.InvalidPrompt");
        return await CompleteAsync("prompts", outcome, "", null, null, service, token);
    }

    public async Task<IActionResult> OnPostPlaygroundAsync(long[]? providers, BillingService service, long? prompt, string? language,
        string? name, string? description, string? instructions, bool approvedSample, IFormFile? image,
        [Bind(Prefix = "Image")] AiImageOptions? options, CancellationToken token)
    {
        if (!await platform.AllowsAsync(PlatformAccess.ManageAi, token)) return Forbid();
        Sample = new(providers ?? [], service, prompt, language ?? "en", name, description, instructions, approvedSample, options);
        await using var file = image?.OpenReadStream();
        var outcome = ModelState.IsValid ? (await ai.PlaygroundAsync(Sample, file, token)).Result : new("Ai.InvalidSettings");
        if (outcome.Success) return RedirectToPage(new { panel = "playground", job = outcome.Job, service, culture = Culture });
        return await CompleteAsync("playground", outcome, "", null, null, service, token);
    }

    public async Task<IActionResult> OnGetImageAsync(Guid operation, CancellationToken token)
    {
        var file = await ai.PlaygroundImageAsync(operation, token);
        return file is null ? NotFound() : File(file.Stream, file.MediaType);
    }

    public async Task<IActionResult> OnGetSampleImageAsync(Guid job, CancellationToken token)
    {
        var file = await ai.PlaygroundSourceAsync(job, token);
        return file is null ? NotFound() : File(file.Stream, file.MediaType);
    }

    private async Task<IActionResult> CompleteAsync(string? area, AiResult result, string prefix, long? id, Guid? worker,
        BillingService? service, CancellationToken token)
    {
        if (result.Success)
        {
            AiNotice = "Ai.Saved";
            return RedirectToPage(new { panel = area, id = result.Id ?? id, worker, service, culture = Culture });
        }
        var field = result.Field == "Digest" ? "Digest" : result.Field is null ? "" : prefix + result.Field;
        ModelState.AddModelError(field, text[result.Error!]);
        await LoadAsync(area, id, worker, null, service, 1, token);
        return Page();
    }

    private async Task LoadAsync(string? area, long? id, Guid? worker, Guid? job, BillingService? service, int page, CancellationToken token)
    {
        Area = Sections.Contains(area) ? area! : "providers";
        Service = service ?? BillingService.ProductTitle;
        PageNumber = Math.Clamp(page, 1, 10000);
        Manage = await platform.AllowsAsync(PlatformAccess.ManageAi, token);
        Verified = Manage && await platform.IsRecentlyVerifiedAsync(token);
        switch (Area)
        {
            case "providers":
            case "models":
            case "routing":
                Providers = await ai.ProvidersAsync(token) ?? [];
                Provider = Providers.FirstOrDefault(row => row.Id == id);
                break;
            case "workers":
                Workers = await ai.WorkersAsync(token) ?? [];
                Worker = Workers.FirstOrDefault(row => row.Id == worker);
                break;
            case "prompts": Prompts = await ai.PromptsAsync(Service, PageNumber, token) ?? []; break;
            case "jobs":
                Jobs = await ai.JobsAsync(PageNumber, token) ?? [];
                if (job.HasValue) Job = await ai.JobAsync(job.Value, 1, token);
                break;
            case "usage": Usage = await ai.UsageAsync(token) ?? []; break;
            case "errors": Errors = await ai.ErrorsAsync(PageNumber, token) ?? []; break;
            case "playground" when Manage:
                Providers = await ai.ProvidersAsync(token) ?? [];
                Prompts = await ai.PromptsAsync(Service, 1, token) ?? [];
                if (job.HasValue) Job = await ai.JobAsync(job.Value, 1, token);
                break;
        }
    }
}
