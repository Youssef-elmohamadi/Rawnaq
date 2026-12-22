using Microsoft.AspNetCore.Mvc;
using Rawnaq.Application.Processing;
using Rawnaq.Application.Projects;
using Rawnaq.Domain.Processing;
using Rawnaq.Web.Localization;
using Rawnaq.Web.Presentation;

namespace Rawnaq.Web.Pages.Account.Projects;

public sealed class ProcessingModel(IProjects projects, UiText text, IProcessingOrchestrator processing) : ProjectPageModel(projects, text)
{
    public ProcessingReadiness? Readiness { get; private set; }
    public ProcessingJobView? Job { get; private set; }
    public Guid? Quotation { get; private set; }
    protected override IReadOnlyList<BreadcrumbSpec> BreadcrumbTail => [new(Labels["Ai.Processing"])];

    public async Task<IActionResult> OnGetAsync(long tenantId, long projectId, Guid? quote, Guid? job, int p, CancellationToken token)
    {
        var error = await LoadAsync(tenantId, projectId, token);
        if (error is not null) return error;
        Quotation = quote;
        Job = quote.HasValue && !job.HasValue ? null : await processing.ReadAsync(tenantId, projectId, job, p, token);
        if (job.HasValue && Job is null) return NotFound();
        if (quote.HasValue && Job is null) Readiness = await processing.ReadinessAsync(tenantId, projectId, quote.Value, token);
        return Page();
    }

    public async Task<IActionResult> OnPostStartAsync(long tenantId, long projectId, Guid quote, [FromForm] bool confirmed, [FromForm] string? consentRevision, CancellationToken token) =>
        await ChangedAsync(tenantId, projectId, quote, null, await processing.StartPublicAsync(tenantId, projectId, quote, confirmed, token, consentRevision ?? ""), token);

    public async Task<IActionResult> OnPostCancelAsync(long tenantId, long projectId, Guid job, CancellationToken token) =>
        await ChangedAsync(tenantId, projectId, null, job, await processing.CancelAsync(tenantId, projectId, job, token), token);

    public async Task<IActionResult> OnPostRetryAsync(long tenantId, long projectId, Guid job, CancellationToken token) =>
        await ChangedAsync(tenantId, projectId, null, job, await processing.RetryAsync(tenantId, projectId, job, token), token);

    public async Task<IActionResult> OnGetProgressAsync(long tenantId, long projectId, Guid job, CancellationToken token)
    {
        Response.Headers.CacheControl = "no-store";
        var row = await processing.ReadAsync(tenantId, projectId, job, 1, token);
        return row is null ? NotFound() : new JsonResult(new { row.Pending, row.Running, row.Succeeded, row.Failed, row.Cancelled,
            row.WorkerAvailable, state = Labels["Ai.Job." + row.State],
            finished = row.State is not (AiJobState.Pending or AiJobState.Running or AiJobState.Cancelling) });
    }

    public async Task<IActionResult> OnGetImageAsync(long tenantId, long projectId, Guid operation, CancellationToken token)
    {
        Response.Headers.CacheControl = "no-store";
        var file = await processing.ResultAsync(tenantId, projectId, operation, token);
        return file is null ? NotFound() : File(file.Stream, file.MediaType);
    }

    private async Task<IActionResult> ChangedAsync(long workspace, long project, Guid? quote, Guid? job, AiResult result, CancellationToken token)
    {
        if (result.Error == "Ai.Forbidden") return Forbid();
        if (result.Success) return RedirectToPage(new { tenantId = workspace, projectId = project, job = result.Job, culture = Culture });
        ModelState.AddModelError(result.Field ?? "", Labels[result.Error!]);
        return await OnGetAsync(workspace, project, quote, job, 1, token);
    }
}
