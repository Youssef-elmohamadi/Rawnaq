using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Rawnaq.Application.Accounts;
using Rawnaq.Domain.Accounts;
using Rawnaq.Web.Accounts;

namespace Rawnaq.Web.Pages.Account;

[Authorize(Policy = IdentityAccess.ActiveMerchantPolicy)]
[EnableRateLimiting("MerchantTeamAttempts")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class TeamModel(IMerchantTeam team, RegistrationSite site) : PageModel
{
    public MerchantTeamView? Team { get; private set; }
    public long TenantId { get; private set; }
    private static string Locale => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
    [TempData] public string? Notice { get; set; }

    public async Task<IActionResult> OnGetAsync([FromRoute] long tenantId, CancellationToken cancellationToken)
    {
        // The authenticated scope is taken from the route. Ignore query/form values of the same name.
        var accountId = tenantId;
        if (!await team.AllowsAsync(accountId, MerchantPermission.View, cancellationToken))
            return Forbid();
        TenantId = accountId;
        Team = await team.ReadAsync(accountId, cancellationToken);
        return Page();
    }

    public Task<IActionResult> OnPostInviteAsync([FromRoute] long tenantId, string? address, MerchantRole role,
        CancellationToken cancellationToken) => FinishAsync(tenantId,
            site.InvitationPage(Request, Locale) is { } landing && ModelState.IsValid
                ? team.InviteAsync(tenantId, address ?? "", role, landing, Locale, cancellationToken)
                : Task.FromResult(MerchantTeamResult.Invalid));

    public Task<IActionResult> OnPostInvitationAsync([FromRoute] long tenantId, long invitationId, bool cancel,
        CancellationToken cancellationToken) => FinishAsync(tenantId,
            ModelState.IsValid
                ? team.ChangeInvitationAsync(tenantId, invitationId, cancel, site.InvitationPage(Request, Locale), Locale, cancellationToken)
                : Task.FromResult(MerchantTeamResult.Invalid));

    public Task<IActionResult> OnPostMemberAsync([FromRoute] long tenantId, long memberId, MerchantRole role, bool remove,
        bool purchase, bool consume, CancellationToken cancellationToken) => FinishAsync(tenantId,
            ModelState.IsValid ? team.ChangeMemberAsync(tenantId, memberId, role, remove, purchase, consume, cancellationToken)
                : Task.FromResult(MerchantTeamResult.Invalid));

    private async Task<IActionResult> FinishAsync(long accountId, Task<MerchantTeamResult> operation)
    {
        var result = await operation;
        if (result == MerchantTeamResult.Forbidden)
            return Forbid();
        Notice = $"Team.Result.{result}";
        return RedirectToPage(new { tenantId = accountId, culture = Locale });
    }
}
