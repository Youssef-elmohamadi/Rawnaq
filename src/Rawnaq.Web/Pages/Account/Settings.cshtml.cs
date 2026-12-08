using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Rawnaq.Application.Accounts;
using Rawnaq.Web.Accounts;

namespace Rawnaq.Web.Pages.Account;

[Authorize]
[EnableRateLimiting("AccountSettingsAttempts")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SettingsModel(IAccountSettings settings, RegistrationSite site) : PageModel
{
    public PersonalSettings? Settings { get; private set; }
    [TempData] public string? Feedback { get; set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        Settings = await settings.ReadAsync(cancellationToken);
        return Settings is null ? Forbid() : Page();
    }

    public async Task<IActionResult> OnPostProfileAsync(string? name, string? locale, string? theme,
        string[]? notifications, CancellationToken cancellationToken)
    {
        var selected = (notifications ?? []).ToHashSet(StringComparer.Ordinal);
        var choices = from channel in Enum.GetValues<NotificationChannel>()
                      from notification in Enum.GetValues<OptionalNotification>()
                      select new NotificationPreference(notification, channel, selected.Contains($"{channel}.{notification}"));
        var result = await settings.SaveAsync(new(name ?? "", locale ?? "", theme ?? "", choices.ToArray()), cancellationToken);
        Feedback = result ? "Settings.Saved" : "Settings.Invalid";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostEmailAsync(string? email, string? password, string? code,
        CancellationToken cancellationToken)
    {
        var landing = site.EmailChangePage(Request, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
        var result = landing is null ? AccountSettingResult.Invalid :
            await settings.RequestEmailAsync(email ?? "", password ?? "", code ?? "", landing, cancellationToken);
        Feedback = result == AccountSettingResult.Success ? "Settings.EmailSent" : "Settings.EmailRejected";
        return RedirectToPage(new { culture = CultureInfo.CurrentUICulture.Name });
    }

    public async Task<IActionResult> OnPostDeletionAsync(bool cancel, string? password, string? code,
        CancellationToken cancellationToken)
    {
        var result = await settings.ChangeDeletionAsync(null, cancel, password ?? "", code ?? "", cancellationToken);
        Feedback = result == AccountSettingResult.Success ? "Settings.Saved" : "Settings.DeletionRejected";
        return RedirectToPage(new { culture = CultureInfo.CurrentUICulture.Name });
    }
}
