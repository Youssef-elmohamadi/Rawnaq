using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Rawnaq.Application.Accounts;
using Rawnaq.Web.Accounts;
using Rawnaq.Web.Localization;

namespace Rawnaq.Web.Pages.Account;

[Authorize(Policy = IdentityAccess.ActiveMerchantPolicy)]
[EnableRateLimiting("MerchantTeamAttempts")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ScopesModel(IMerchantTeam team, IAccountSettings settings, UiText text) : PageModel
{
    public IReadOnlyList<MerchantScope> Scopes { get; private set; } = [];
    public IReadOnlyList<ReceivedInvitation> Invitations { get; private set; } = [];
    public bool CanCreate { get; private set; }
    public bool Creating { get; private set; }
    public long? Accepting { get; private set; }
    public string? Name { get; private set; }
    public Guid SubmissionId { get; private set; } = Guid.NewGuid();
    [TempData] public string? Notice { get; set; }
    private static string Culture => CultureInfo.CurrentUICulture.Name;

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
        Creating = CanCreate && Request.Query["create"] == "1";
    }

    private async Task LoadAsync(CancellationToken token)
    {
        Scopes = await team.ScopesAsync(token);
        CanCreate = await settings.CanCreateWorkspaceAsync(token);
        Invitations = await team.ReceivedInvitationsAsync(token);
    }

    public async Task<IActionResult> OnPostCreateAsync(string? name, Guid submissionId, CancellationToken cancellationToken)
    {
        Name = name;
        Creating = true;
        ModelState.Issue("create.name", string.IsNullOrWhiteSpace(name) ? "Ws.NameRequired" : FormValidation.Name(name), text);
        if (submissionId == Guid.Empty) ModelState.Issue("", "Journey.RequestExpired", text);
        else SubmissionId = submissionId;
        if (ModelState.IsValid)
        {
            var id = await settings.CreateWorkspaceAsync(name!, submissionId, cancellationToken);
            if (id is null) return Forbid();
            Notice = "Ws.Created";
            return RedirectToPage(new { workspace = id, culture = Culture });
        }
        await LoadAsync(cancellationToken);
        return CanCreate ? Page() : Forbid();
    }

    public async Task<IActionResult> OnPostAcceptAsync(long invitationId, string? invitationLink, CancellationToken cancellationToken)
    {
        var fragment = invitationLink is { Length: <= 2048 } && Uri.TryCreate(invitationLink, UriKind.Absolute, out var link) &&
            (link.Scheme == Uri.UriSchemeHttps || link.Scheme == Uri.UriSchemeHttp && link.IsLoopback)
            ? link.Fragment : "";
        if (ModelState.IsValid && invitationId > 0 && fragment.Length == 65 &&
            await team.AcceptAsync(fragment[1..], null, cancellationToken, invitationId) == MerchantTeamResult.Success)
        {
            Notice = "Team.Accepted";
            return RedirectToPage(new { workspace = Request.Query["workspace"].ToString(), culture = Culture });
        }
        Accepting = invitationId;
        ModelState.Issue("accept.invitationLink", "Validation.InvitationInvalid", text);
        await LoadAsync(cancellationToken);
        return Page();
    }

    public async Task<IActionResult> OnPostDeclineAsync(long invitationId, CancellationToken cancellationToken)
    {
        var result = await team.DeclineAsync(invitationId, cancellationToken);
        if (result == MerchantTeamResult.Forbidden) return Forbid();
        Notice = result == MerchantTeamResult.Success ? "Ws.Declined" : "Validation.InvitationInvalid";
        return RedirectToPage(new { workspace = Request.Query["workspace"].ToString(), culture = Culture });
    }
}
