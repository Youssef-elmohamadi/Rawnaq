using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Rawnaq.Application.Accounts;

namespace Rawnaq.Web.Pages.Account;

[Authorize(Policy = IdentityAccess.ActiveMerchantPolicy)]
[EnableRateLimiting("AccountSettingsAttempts")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class TenantSettingsModel(IAccountSettings settings) : PageModel
{
    public long TenantId { get; private set; }
    [TempData] public string? Feedback { get; set; }
    public TenantSettings? Settings { get; private set; }

    public async Task<IActionResult> OnGetAsync([FromRoute] long tenantId, CancellationToken cancellationToken)
    {
        TenantId = tenantId;
        Settings = await settings.ReadTenantAsync(tenantId, cancellationToken);
        return Settings is null ? NotFound() : Page();
    }

    public async Task<IActionResult> OnPostRenameAsync([FromRoute] long tenantId, string? name, CancellationToken cancellationToken) =>
        Report(tenantId, await settings.RenameTenantAsync(tenantId, name ?? "", cancellationToken));

    public async Task<IActionResult> OnPostLeaveAsync([FromRoute] long tenantId, CancellationToken cancellationToken)
    {
        var result = await settings.LeaveAsync(tenantId, cancellationToken);
        return result == AccountSettingResult.Success ? RedirectToPage("./Login") : Report(tenantId, result);
    }

    public async Task<IActionResult> OnPostDeletionAsync([FromRoute] long tenantId, bool cancel, string? password, string? code,
        CancellationToken cancellationToken) =>
        Report(tenantId, await settings.ChangeDeletionAsync(tenantId, cancel, password ?? "", code ?? "", cancellationToken));

    private IActionResult Report(long tenantId, AccountSettingResult result)
    {
        if (result == AccountSettingResult.Forbidden)
            return Forbid();
        Feedback = result == AccountSettingResult.Success ? "Settings.Saved" : "Settings.Invalid";
        return RedirectToPage(new { tenantId, culture = CultureInfo.CurrentUICulture.Name });
    }
}
