using Microsoft.AspNetCore.Mvc;
using Rawnaq.Application.Projects;
using Rawnaq.Domain.Projects;
using Rawnaq.Web.Localization;

namespace Rawnaq.Web.Pages.Account.Projects;

public sealed class IndexModel(IProjects projects, UiText text) : ProjectPageModel(projects, text)
{
    public ProjectPage Listing { get; private set; } = null!;
    public IReadOnlyList<ProjectStore> Stores { get; private set; } = [];
    public bool TableView { get; private set; }
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }
    [BindProperty(SupportsGet = true)] public ProjectStatus? Status { get; set; }
    [BindProperty(SupportsGet = true)] public long? StoreId { get; set; }
    [BindProperty(SupportsGet = true)] public ProjectSort Sort { get; set; }
    [BindProperty(SupportsGet = true)] public DateOnly? CreatedFrom { get; set; }
    [BindProperty(SupportsGet = true)] public DateOnly? CreatedThrough { get; set; }
    [BindProperty(SupportsGet = true)] public string? StoreSearch { get; set; }
    [BindProperty(SupportsGet = true, Name = "p")] public int PageNumber { get; set; } = 1;

    public async Task<IActionResult> OnGetAsync([FromRoute] long tenantId, [FromQuery] string? view, CancellationToken token)
    {
        Workspace = tenantId;
        TableView = string.Equals(view, "table", StringComparison.OrdinalIgnoreCase);
        if (Search?.Length > 160) Search = Search[..160];
        if (CreatedFrom > CreatedThrough) ModelState.AddModelError(nameof(CreatedThrough), Labels["Validation.DateRange"]);
        if (CreatedFrom is { Year: < 1000 }) ModelState.AddModelError(nameof(CreatedFrom), Labels["Validation.InvalidValue"]);
        if (CreatedThrough is { Year: < 1000 }) ModelState.AddModelError(nameof(CreatedThrough), Labels["Validation.InvalidValue"]);
        var validDates = ModelState.IsValid;
        var result = await Projects.ListAsync(tenantId, new(Search, Status, StoreId, Sort, PageNumber,
            validDates ? CreatedFrom : null, validDates ? CreatedThrough : null), token);
        if (result is null) return NotFound();
        Listing = result;
        Stores = await Projects.StoresAsync(tenantId, StoreSearch, StoreId, token, activeOnly: false);
        ActiveStore = Stores.FirstOrDefault(store => store.Id == StoreId);
        return Page();
    }
}
