using Microsoft.AspNetCore.Mvc;
using Rawnaq.Application.Projects;
using Rawnaq.Domain.Projects;
using Rawnaq.Web.Localization;
using Rawnaq.Web.Presentation;

namespace Rawnaq.Web.Pages.Account.Projects;

public sealed class ReviewModel(IProjects projects, UiText text) : ProjectPageModel(projects, text)
{
    public override ProjectStep CurrentStep => ProjectStep.Review;
    public ReviewPage Listing { get; private set; } = null!;
    public string? Search { get; private set; }
    public CatalogFilter Filter { get; private set; }

    protected override IReadOnlyList<BreadcrumbSpec> BreadcrumbTail => [ReviewBreadcrumb];

    public async Task<IActionResult> OnGetAsync([FromRoute] long tenantId, [FromRoute] long projectId,
        string? search, CatalogFilter filter, int p, CancellationToken token) =>
        await PrepareAsync(tenantId, projectId, search, filter, p, token) ?? Page();

    public async Task<IActionResult> OnPostRemoveAsync([FromRoute] long tenantId, [FromRoute] long projectId,
        Guid version, long[] selected, string? search, CatalogFilter filter, int p, CancellationToken token)
    {
        if (await PrepareAsync(tenantId, projectId, search, filter, p, token) is { } failure) return failure;
        if (!ModelState.IsValid) return Page();
        if (Error(await Projects.RemoveProductsAsync(tenantId, projectId, version, selected, token)) is { } error) return error;
        Notice("Project.ProductsRemoved");
        return To("./Review", new { tenantId, projectId, search, filter, p, culture = Culture });
    }

    public async Task<IActionResult> OnPostConfirmAsync([FromRoute] long tenantId, [FromRoute] long projectId, Guid version, CancellationToken token)
    {
        if (await PrepareAsync(tenantId, projectId, null, CatalogFilter.All, 1, token) is { } failure) return failure;
        if (!ModelState.IsValid) return Page();
        if (Error(await Projects.ConfirmAsync(tenantId, projectId, version, token)) is { } error) return error;
        Notice("Project.Confirmed");
        return To("./Review");
    }

    public async Task<IActionResult> OnPostMatchAsync([FromRoute] long tenantId, [FromRoute] long projectId, Guid version, CancellationToken token)
    {
        if (await PrepareAsync(tenantId, projectId, null, CatalogFilter.All, 1, token) is { } failure) return failure;
        if (!ModelState.IsValid) return Page();
        if (Error(await Projects.MatchAsync(tenantId, projectId, version, token)) is { } error) return error;
        Notice("Project.Matched");
        return To("./Images");
    }

    private async Task<IActionResult?> PrepareAsync(long workspace, long project, string? search, CatalogFilter filter, int page, CancellationToken token)
    {
        if (await LoadAsync(workspace, project, token) is { } error) return error;
        Search = search?.Length > 160 ? search[..160] : search;
        Filter = Enum.IsDefined(filter) ? filter : CatalogFilter.All;
        var review = await Projects.ReviewAsync(workspace, project, Search, Filter, page, token);
        if (review is null) return NotFound();
        Listing = review;
        Uploads = await Projects.UploadsAsync(workspace, project, token);
        return null;
    }
}
