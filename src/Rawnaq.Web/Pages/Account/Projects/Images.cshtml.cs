using Microsoft.AspNetCore.Mvc;
using Rawnaq.Application.Projects;
using Rawnaq.Domain.Projects;
using Rawnaq.Web.Localization;
using Rawnaq.Web.Presentation;

namespace Rawnaq.Web.Pages.Account.Projects;

public sealed class ImagesModel(IProjects projects, UiText text) : ProjectPageModel(projects, text)
{
    public override ProjectStep CurrentStep => ProjectStep.Mapping;
    public ImagePage Listing { get; private set; } = null!;
    public MatchState? Filter { get; private set; }
    public long? ProductId { get; private set; }
    public long? Editing { get; private set; }
    public string? Search { get; private set; }
    public IReadOnlyList<ProductRow> Options { get; private set; } = [];
    public IReadOnlyList<ProductRow> Candidates { get; private set; } = [];
    public long? SelectedProduct { get; private set; }
    public int SelectedOrder { get; private set; }
    public bool SelectedPrimary { get; private set; }

    protected override IReadOnlyList<BreadcrumbSpec> BreadcrumbTail => ProductId is { } product
        ? [ReviewBreadcrumb, new(Listing.ProductName ?? Labels["Project.UnnamedProduct"], ProjectPageHref("Product", product)),
            new(Labels["Project.ImageManager"])]
        : [new(Labels["Project.ImageManager"])];

    public async Task<IActionResult> OnGetAsync([FromRoute] long tenantId, [FromRoute] long projectId, MatchState? filter,
        long? productId, long? edit, string? search, int p, CancellationToken token) =>
        await PrepareAsync(tenantId, projectId, filter, productId, edit, search, p, token) ?? Page();

    public async Task<IActionResult> OnPostChangeAsync([FromRoute] long tenantId, [FromRoute] long projectId,
        long image, Guid version, long? product, bool remove, bool primary, int order, MatchState? filter,
        long? productId, string? search, int p, CancellationToken token)
    {
        if (await PrepareAsync(tenantId, projectId, filter, productId, image, search, p, token) is { } failure) return failure;
        SelectedProduct = product;
        SelectedOrder = order;
        SelectedPrimary = primary;
        if (!ModelState.IsValid) return Page();
        if (Error(await Projects.ChangeImageAsync(tenantId, projectId, image, version, product, remove, primary, order, token)) is { } error) return error;
        Notice(remove ? "Project.ImageRemoved" : "Project.ImageSaved");
        return To("./Images", new { tenantId, projectId, filter, productId, p, culture = Culture });
    }

    public async Task<IActionResult> OnGetContentAsync([FromRoute] long tenantId, [FromRoute] long projectId,
        long image, bool download, CancellationToken token)
    {
        var file = await Projects.OpenImageAsync(tenantId, projectId, image, token);
        if (file is null) return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return download ? File(file.Stream, file.MediaType, file.Name) : File(file.Stream, file.MediaType);
    }

    public async Task<IActionResult> OnGetThumbnailAsync([FromRoute] long tenantId, [FromRoute] long projectId,
        long image, CancellationToken token)
    {
        var file = await Projects.OpenThumbnailAsync(tenantId, projectId, image, token);
        if (file is null) return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(file.Stream, file.MediaType);
    }

    private async Task<IActionResult?> PrepareAsync(long workspace, long project, MatchState? filter,
        long? product, long? edit, string? search, int page, CancellationToken token)
    {
        if (await LoadAsync(workspace, project, token) is { } error) return error;
        Filter = filter;
        ProductId = product;
        var result = await Projects.ImagesAsync(workspace, project, filter, product, page, token);
        if (result is null) return NotFound();
        Listing = result;
        if (CanEdit && edit is { } id && result.Items.FirstOrDefault(row => row.Id == id) is { } selected)
        {
            Editing = id;
            Search = search?.Length > 160 ? search[..160] : search;
            SelectedProduct = selected.ProductId;
            SelectedOrder = selected.Order is > 0 and <= 25000 ? selected.Order : 0;
            SelectedPrimary = selected.ProductId.HasValue && selected.Order == 0;
            Options = (await Projects.ReviewAsync(workspace, project, Search, CatalogFilter.All, 1, token))?.Items ?? [];
            Candidates = await Projects.ImageCandidatesAsync(workspace, project, id, token);
        }
        return null;
    }
}
