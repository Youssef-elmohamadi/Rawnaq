using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Rawnaq.Application.Accounts;
using Rawnaq.Domain.Accounts;
using Rawnaq.Web.Accounts;
using Rawnaq.Web.Localization;

namespace Rawnaq.Web.Pages.Account;

[Authorize(Policy = IdentityAccess.ActiveMerchantPolicy)]
[EnableRateLimiting("MerchantTeamAttempts")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class TeamModel(IMerchantTeam team, RegistrationSite site, UiText text) : PageModel
{
    public MerchantTeamView? Team { get; private set; }
    public bool EditingInvite { get; private set; }
    public string? EnteredAddress { get; private set; }
    public MerchantRole? EnteredRole { get; private set; }
    public long? EditingMember { get; private set; }
    public bool RemovingMember { get; private set; }
    public bool Purchase { get; private set; }
    public bool Consume { get; private set; }
    public long TenantId { get; private set; }
    private static string Locale => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
    [TempData] public string? Notice { get; set; }

    public async Task<IActionResult> OnGetAsync([FromRoute] long tenantId, CancellationToken cancellationToken)
    {
        // The authenticated scope is taken from the route. Ignore query/form values of the same name.
        var accountId = tenantId;
        TenantId = accountId;
        Team = await team.ReadAsync(accountId, cancellationToken);
        return Team is null ? Forbid() : Page();
    }

    public async Task<IActionResult> OnPostInviteAsync([FromRoute] long tenantId, string? address, MerchantRole? role,
        CancellationToken cancellationToken)
    {
        EditingInvite = true;
        EnteredAddress = address?.Trim();
        EnteredRole = role;
        ModelState.Issue("invite.address", FormValidation.Email(address), text);
        if (role is null || !Enum.IsDefined(role.Value)) ModelState.Issue("invite.role", "Validation.SelectRole", text);
        var landing = site.InvitationPage(Request, Locale);
        if (landing is null) ModelState.Issue("", "Validation.MailUnavailable", text);
        if (!ModelState.IsValid || role is null || landing is null) return await OnGetAsync(tenantId, cancellationToken);
        var result = await team.InviteAsync(tenantId, EnteredAddress!, role.Value, landing, Locale, cancellationToken);
        if (result is MerchantTeamResult.PendingInvitation or MerchantTeamResult.AlreadyMember)
            ModelState.Issue("invite.address", result == MerchantTeamResult.PendingInvitation
                ? "Validation.PendingInvitation" : "Validation.AlreadyMember", text);
        return await FinishAsync(tenantId, result, "Validation.InviteQueued", "Validation.InviteConflict", cancellationToken);
    }

    public async Task<IActionResult> OnPostInvitationAsync([FromRoute] long tenantId, long invitationId, bool cancel,
        CancellationToken cancellationToken)
    {
        var result = invitationId > 0 && ModelState.IsValid
            ? await team.ChangeInvitationAsync(tenantId, invitationId, cancel, site.InvitationPage(Request, Locale), Locale, cancellationToken)
            : MerchantTeamResult.Invalid;
        return await FinishAsync(tenantId, result, cancel ? "Validation.InviteCancelled" : "Validation.InviteQueued",
            "Validation.InviteConflict", cancellationToken);
    }

    public async Task<IActionResult> OnPostMemberAsync([FromRoute] long tenantId, long memberId, MerchantRole? role, bool remove,
        bool purchase, bool consume, CancellationToken cancellationToken)
    {
        RemovingMember = remove;
        EditingMember = memberId;
        EnteredRole = role;
        Purchase = purchase;
        Consume = consume;
        if (!remove && (role is null || !Enum.IsDefined(role.Value))) ModelState.Issue("member.role", "Validation.SelectRole", text);
        if (!remove && (purchase && role != MerchantRole.Manager || consume && role != MerchantRole.Editor))
            ModelState.Issue("member.role", "Validation.Grants", text);
        var result = ModelState.IsValid && memberId > 0
            ? await team.ChangeMemberAsync(tenantId, memberId, role.GetValueOrDefault(), remove, purchase, consume, cancellationToken)
            : MerchantTeamResult.Invalid;
        return await FinishAsync(tenantId, result, "Team.Result.Success", "Validation.MemberConflict", cancellationToken);
    }

    private async Task<IActionResult> FinishAsync(long tenantId, MerchantTeamResult result, string success, string failure,
        CancellationToken cancellationToken)
    {
        if (result == MerchantTeamResult.Forbidden) return Forbid();
        if (result != MerchantTeamResult.Success)
        {
            if (ModelState.IsValid) ModelState.Issue("", result == MerchantTeamResult.Cooldown ? "Validation.WaitMinute" : failure, text);
            return await OnGetAsync(tenantId, cancellationToken);
        }
        Notice = success;
        return RedirectToPage(new { tenantId, culture = Locale });
    }
}
