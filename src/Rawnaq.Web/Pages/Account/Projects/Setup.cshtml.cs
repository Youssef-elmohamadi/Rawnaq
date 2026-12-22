using Microsoft.AspNetCore.Mvc;
using Rawnaq.Application.Projects;
using Rawnaq.Domain.Projects;
using Rawnaq.Web.Localization;
using Rawnaq.Web.Presentation;

namespace Rawnaq.Web.Pages.Account.Projects;

public sealed class SetupModel(IProjects projects, UiText text) : ProjectPageModel(projects, text)
{
    public ProjectAccess Access { get; private set; } = null!;
    public IReadOnlyList<ProjectStore> Stores { get; private set; } = [];
    public bool HasStore { get; private set; }
    public string? StoreSearch { get; private set; }
    public SetupFields Input { get; private set; } = new();

    protected override IReadOnlyList<BreadcrumbSpec> BreadcrumbTail =>
        [new(Labels[ProjectId > 0 ? "Project.Edit" : "Project.Add"])];

    public async Task<IActionResult> OnGetAsync([FromRoute] long tenantId, [FromRoute] long? projectId,
        long? storeId, string? storeSearch, CancellationToken token)
    {
        var failure = await PrepareAsync(tenantId, projectId, storeId, storeSearch, token);
        if (failure is not null) return failure;
        Input = projectId.HasValue
            ? new() { Version = View.Version, Name = View.Row.Name, Description = View.Description, StoreId = View.Row.StoreId }
            : new() { Version = Guid.NewGuid(), StoreId = ActiveStore?.Id ?? 0 };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync([FromRoute] long tenantId, [FromRoute] long? projectId,
        [Bind(Prefix = "Input")] SetupFields input, string? storeSearch, CancellationToken token)
    {
        Input = input;
        var failure = await PrepareAsync(tenantId, projectId, input.StoreId, storeSearch, token);
        if (failure is not null) return failure;
        if (!ModelState.IsValid) return Page();
        var result = await Projects.SaveAsync(tenantId, projectId, input.Version,
            new(input.StoreId, input.Name, input.Description), token);
        if (Error(result, "Input.") is { } error) return error;
        ProjectId = result.Id!.Value;
        Notice(projectId.HasValue ? "Project.Saved" : "Project.Created");
        return To("./Details", new { tenantId, projectId = ProjectId, section = projectId.HasValue ? "details" : "preferences", culture = Culture });
    }

    private async Task<IActionResult?> PrepareAsync(long workspace, long? project, long? store, string? search, CancellationToken token)
    {
        Workspace = workspace;
        if (await Projects.AccessAsync(workspace, token) is not { } access) return NotFound();
        if (!access.Edit) return Forbid();
        Access = access;
        if (project is { } id)
        {
            if (await LoadAsync(workspace, id, token) is { } error) return error;
            if (View.Row.Status != ProjectStatus.Draft) return Forbid();
            return null;
        }
        StoreSearch = search?.Length <= 160 ? search : null;
        Stores = await Projects.StoresAsync(workspace, StoreSearch, store, token);
        ActiveStore = Stores.FirstOrDefault(option => option.Id == store);
        HasStore = Stores.Count > 0 || StoreSearch is not null && (await Projects.StoresAsync(workspace, null, null, token)).Count > 0;
        return null;
    }

    public sealed class SetupFields
    {
        public Guid Version { get; set; }
        public long StoreId { get; set; }
        public string? Name { get; set; }
        public string? Description { get; set; }
    }
}
