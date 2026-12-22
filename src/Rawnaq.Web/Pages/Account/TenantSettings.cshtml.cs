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
[EnableRateLimiting("AccountSettingsAttempts")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class TenantSettingsModel(IAccountSettings settings, UiText text, TimeProvider clock) : PageModel
{
    public bool Leaving { get; private set; }
    public bool Deleting { get; private set; }
    public string? ConfirmedName { get; private set; }
    public int RemainingDays => Settings?.Deletion.ExecuteAfter is { } deadline
        ? Math.Max(0, (int)Math.Ceiling((deadline - clock.GetUtcNow().UtcDateTime).TotalDays)) : 0;
    public string? EnteredName { get; private set; }
    public long TenantId { get; private set; }
    [TempData] public string? Feedback { get; set; }
    public TenantSettings? Settings { get; private set; }

    public async Task<IActionResult> OnGetAsync([FromRoute] long tenantId, CancellationToken cancellationToken)
    {
        TenantId = tenantId;
        Settings = await settings.ReadTenantAsync(tenantId, cancellationToken);
        return Settings is null ? NotFound() : Page();
    }

    public async Task<IActionResult> OnPostRenameAsync([FromRoute] long tenantId, string? name, CancellationToken cancellationToken)
    {
        ModelState.Issue("rename.name", string.IsNullOrWhiteSpace(name) ? "Ws.NameRequired" : FormValidation.Name(name), text);
        if (!ModelState.IsValid)
        {
            var page = await OnGetAsync(tenantId, cancellationToken);
            EnteredName = name ?? "";
            return page;
        }
        var result = await settings.RenameTenantAsync(tenantId, name!, cancellationToken);
        if (result == AccountSettingResult.Forbidden) return Forbid();
        if (result != AccountSettingResult.Success)
        {
            EnteredName = name;
            ModelState.Issue("rename.name", "Validation.SaveFailed", text);
            return await OnGetAsync(tenantId, cancellationToken);
        }
        Feedback = "Settings.Saved";
        return RedirectToPage(new { tenantId, culture = CultureInfo.CurrentUICulture.Name });
    }

    public async Task<IActionResult> OnPostLeaveAsync([FromRoute] long tenantId, CancellationToken cancellationToken)
    {
        var result = await settings.LeaveAsync(tenantId, cancellationToken);
        if (result == AccountSettingResult.Forbidden) return Forbid();
        if (result != AccountSettingResult.Success)
        {
            Leaving = true;
            ModelState.Issue("", "Validation.MemberConflict", text);
            return await OnGetAsync(tenantId, cancellationToken);
        }
        TempData["WorkspaceLeft"] = true;
        return RedirectToPage("./Login", new { culture = CultureInfo.CurrentUICulture.Name });
    }

    public async Task<IActionResult> OnPostDeletionAsync([FromRoute] long tenantId, bool cancel, string? confirmationName, string? password, string? code,
        CancellationToken cancellationToken)
    {
        var page = await OnGetAsync(tenantId, cancellationToken);
        if (Settings is null || !Settings.IsOwner) return Forbid();
        Deleting = true;
        ConfirmedName = confirmationName;
        if (!cancel && (string.IsNullOrWhiteSpace(Settings.Name) || !string.Equals(confirmationName?.Trim(), Settings.Name, StringComparison.Ordinal)))
            ModelState.Issue("deletion.confirmationName", "Ws.NameMismatch", text);
        ModelState.CheckProof("deletion", password, code, Settings.UsesMfa, text);
        if (!ModelState.IsValid) return page;
        var result = await settings.ChangeDeletionAsync(tenantId, cancel, password!, code ?? "", cancellationToken, confirmationName);
        if (result != AccountSettingResult.Success)
        {
            if (result == AccountSettingResult.Invalid && !cancel)
                ModelState.Issue("deletion.confirmationName", "Ws.NameMismatch", text);
            else ModelState.Issue("", result == AccountSettingResult.Conflict ? "Validation.DeletionConflict" : "Settings.DeletionRejected", text);
            return await OnGetAsync(tenantId, cancellationToken);
        }
        Feedback = cancel ? "Validation.DeletionCancelled" : "Validation.DeletionRequested";
        return RedirectToPage(new { tenantId, culture = CultureInfo.CurrentUICulture.Name });
    }
}
