using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Projects;
using Rawnaq.Domain.Projects;
using Rawnaq.Web.Localization;
using Rawnaq.Web.Presentation;

namespace Rawnaq.Web.Pages.Account.Projects;

public sealed record ProjectImageThumbnail(long Workspace, long ProjectId, long ImageId, string Culture, string Label);

public sealed record ProjectEmptyState(string Title, string? Help = null, (string Label, string? Href)? Action = null,
    (string Label, string? Href)? Secondary = null, string Icon = "inbox");

public sealed record ProjectListActions(IndexModel Page, ProjectRow Row);

public sealed record ProjectImageActions(ProjectPageModel Page, ProjectImage Image, MatchState? Filter = null,
    long? ProductId = null, int PageNumber = 1, bool Editing = false);

[Authorize(Policy = IdentityAccess.ActiveMerchantPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public abstract class ProjectPageModel(IProjects projects, UiText text) : PageModel
{
    protected IProjects Projects { get; } = projects;
    protected UiText Labels { get; } = text;
    public long Workspace { get; protected set; }
    public long ProjectId { get; protected set; }
    public ProjectStore? ActiveStore { get; protected set; }
    public ProjectView View { get; private set; } = null!;
    public IReadOnlyList<IntakeUpload> Uploads { get; protected set; } = [];
    public ProjectImportProgress ImportProgress => ProjectImportProgress.From(Uploads);
    public virtual ProjectStep CurrentStep => ProjectStep.Information;
    public string Culture => CultureInfo.CurrentUICulture.Name;
    public bool CanEdit => View.Access.Edit && Project.IsEditable(View.Row.Status);

    public IReadOnlyList<BreadcrumbSpec> ProjectBreadcrumbs()
    {
        var trail = new List<BreadcrumbSpec>
        {
            new(Labels["Project.List"], Url.Page("/Account/Projects/Index",
                new { tenantId = Workspace, storeId = ActiveStore?.Id, culture = Culture }))
        };
        if (View is { } project)
            trail.Add(new(project.Row.Name, ProjectPageHref("Details")));
        trail.AddRange(BreadcrumbTail);
        return trail;
    }

    protected virtual IReadOnlyList<BreadcrumbSpec> BreadcrumbTail => [];
    protected BreadcrumbSpec ReviewBreadcrumb => new(Labels["Project.Review"], ProjectPageHref("Review"));
    protected string? ProjectPageHref(string page, long? productId = null) =>
        Url.Page("/Account/Projects/" + page, new { tenantId = Workspace, projectId = ProjectId, productId, culture = Culture });

    protected async Task<IActionResult?> LoadAsync(long workspace, long project, CancellationToken token)
    {
        Workspace = workspace;
        ProjectId = project;
        var result = await Projects.ReadAsync(workspace, project, token);
        if (result is null) return NotFound();
        View = result;
        ActiveStore = new(result.Row.StoreId, result.Row.Store);
        return null;
    }

    protected IActionResult? Error(ProjectResult result, string prefix = "")
    {
        if (result.Error is null) return null;
        if (result.Error == "Project.Forbidden") return Forbid();
        if (result.Error == "Project.Missing") return NotFound();
        var field = result.Field is null ? "" : prefix + result.Field;
        ModelState.AddModelError(field, Labels[result.Error]);
        return Page();
    }

    protected IActionResult To(string page, object? values = null) =>
        RedirectToPage(page, values ?? new { tenantId = Workspace, projectId = ProjectId, culture = Culture });

    protected void Notice(string key) => TempData[NoticeKey] = key;
    public string? ReadNotice() => TempData[NoticeKey] as string;
    private string NoticeKey => $"ProjectNotice:{Workspace}:{ProjectId}";
}
