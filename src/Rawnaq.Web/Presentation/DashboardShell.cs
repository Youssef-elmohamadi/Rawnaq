using Rawnaq.Application.Accounts;

namespace Rawnaq.Web.Presentation;

public sealed record DashboardLink(string Page, string Label, string Icon, string Url, string Group, bool Active);
public sealed record ProjectBreadcrumbTrail(BreadcrumbSpec Home, BreadcrumbSpec Workspace, BreadcrumbSpec? Store,
    IReadOnlyList<BreadcrumbSpec> Pages);
public sealed record DashboardShell(string Home, string Name, string Role, string Initial,
    IReadOnlyList<DashboardLink> Links, IReadOnlyList<MerchantScope> Workspaces, MerchantScope? Current, bool Held, bool CanCreateWorkspace,
    ProjectBreadcrumbTrail? ProjectTrail = null);

public sealed record DashboardHeading(string Title, string? Description = null, BreadcrumbSpec? Action = null);

public sealed record WorkspaceMemberEditor(Rawnaq.Web.Pages.Account.TeamModel Page, MerchantTeamMember? Member);
