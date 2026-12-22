using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Rawnaq.Application.Accounts;
using Rawnaq.Web.Accounts;
using Rawnaq.Web.Localization;

namespace Rawnaq.Web.Pages.Account;

[Authorize]
[EnableRateLimiting("AccountSettingsAttempts")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SettingsModel(IAccountSettings settings, RegistrationSite site, UiText text) : PageModel
{
    public AccountPreferences? DraftPreferences { get; private set; }
    public string? EnteredEmail { get; private set; }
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
        var draft = new AccountPreferences(name ?? "", locale ?? "", theme ?? "", choices.ToArray());
        ModelState.Issue("profile.name", FormValidation.Name(name), text);
        if (locale is not ("ar" or "en")) ModelState.Issue("profile.locale", "Validation.InvalidValue", text);
        if (theme is not ("light" or "dark" or "system")) ModelState.Issue("profile.theme", "Validation.InvalidValue", text);
        if (selected.Except(draft.Notifications.Select(c => $"{c.Channel}.{c.Event}")).Any())
            ModelState.Issue("profile.notifications", "Validation.InvalidValue", text);
        if (!ModelState.IsValid || !await settings.SaveAsync(draft, cancellationToken))
        {
            if (ModelState.IsValid) ModelState.Issue("", "Validation.SaveFailed", text);
            var page = await OnGetAsync(cancellationToken);
            DraftPreferences = draft;
            return page;
        }
        Feedback = "Settings.Saved";
        return RedirectToPage(new { workspace = Request.Query["workspace"].ToString(), culture = locale });
    }

    public async Task<IActionResult> OnPostEmailAsync(string? email, string? password, string? code,
        CancellationToken cancellationToken)
    {
        Settings = await settings.ReadAsync(cancellationToken);
        if (Settings is null) return Forbid();
        EnteredEmail = email?.Trim();
        ModelState.Issue("email.email", FormValidation.Email(email), text);
        ModelState.CheckProof("email", password, code, Settings.UsesMfa, text);
        var landing = site.EmailChangePage(Request, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
        if (landing is null) ModelState.Issue("", "Validation.MailUnavailable", text);
        if (!ModelState.IsValid || landing is null) return Page();
        var result = await settings.RequestEmailAsync(EnteredEmail!, password!, code ?? "", landing, cancellationToken);
        if (result != AccountSettingResult.Success)
        {
            if (User.Identity?.IsAuthenticated != true) return Challenge();
            if (result == AccountSettingResult.Invalid && string.Equals(EnteredEmail, Settings.Email, StringComparison.OrdinalIgnoreCase))
                ModelState.Issue("email.email", "Validation.DifferentEmail", text);
            else
                ModelState.Issue("", result == AccountSettingResult.Conflict ? "Validation.WaitMinute" : "Settings.EmailRejected", text);
            return Page();
        }
        Feedback = "Validation.EmailRequest";
        return RedirectToPage(new { workspace = Request.Query["workspace"].ToString(), culture = CultureInfo.CurrentUICulture.Name });
    }

    public async Task<IActionResult> OnPostDeletionAsync(bool cancel, string? password, string? code,
        CancellationToken cancellationToken)
    {
        Settings = await settings.ReadAsync(cancellationToken);
        if (Settings is null) return Forbid();
        ModelState.CheckProof("deletion", password, code, Settings.UsesMfa, text);
        if (!ModelState.IsValid) return Page();
        var result = await settings.ChangeDeletionAsync(null, cancel, password ?? "", code ?? "", cancellationToken);
        Feedback = result switch
        {
            AccountSettingResult.Success => cancel ? "Validation.DeletionCancelled" : "Validation.DeletionRequested",
            AccountSettingResult.Conflict => "Validation.DeletionConflict",
            _ => "Settings.DeletionRejected"
        };
        return RedirectToPage(new { workspace = Request.Query["workspace"].ToString(), culture = CultureInfo.CurrentUICulture.Name });
    }
}
