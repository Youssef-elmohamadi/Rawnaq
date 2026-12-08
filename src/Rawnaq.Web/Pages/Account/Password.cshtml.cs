using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Rawnaq.Application.Accounts;
using Rawnaq.Web.Accounts;
using Rawnaq.Web.Localization;

namespace Rawnaq.Web.Pages.Account;

[EnableRateLimiting(IdentityAccess.PasswordAttemptPolicy)]
public sealed class PasswordModel(IPasswordRecovery recovery, IRecoverySubmission submissions, IAccountSessions sessions,
    RegistrationSite site, IDataProtectionProvider protection, UiText text) : PageModel
{
    private const string CookieName = "Rawnaq.PasswordRecovery";
    private readonly ITimeLimitedDataProtector state = protection.CreateProtector("Rawnaq.PasswordRecovery.Pending.v1")
        .ToTimeLimitedDataProtector();
    [BindProperty(SupportsGet = true)] public string Mode { get; set; } = "";
    [BindProperty(SupportsGet = true)] public Guid? Flow { get; set; }
    [BindProperty] public string? Email { get; set; }
    [BindProperty] public string? Current { get; set; }
    [BindProperty] public string? NewPassword { get; set; }
    [BindProperty] public string? Confirmation { get; set; }
    public string Locale => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
    public string OtherLocale => Locale == "ar" ? "en" : "ar";
    public bool CanSubmit { get; private set; } = true;
    public string? Feedback { get; private set; }

    public IActionResult OnGet()
    {
        Response.Headers.CacheControl = "no-store";
        if (CheckMode() is { } error)
            return error;
        if (Mode == "reset" && Flow is not null && ReadToken() is null)
        {
            CanSubmit = false;
            Feedback = "Recovery.LinkInvalid";
        }
        return Page();
    }

    public IActionResult OnPostStage(string? token)
    {
        Response.Headers.CacheControl = "no-store";
        if (Mode != "reset" || token is not { Length: 64 } || !token.All(char.IsAsciiHexDigit))
            return BadRequest();
        var flow = Guid.NewGuid();
        Response.Cookies.Append(CookieName, state.Protect(flow.ToString("N") + token, TimeSpan.FromMinutes(30)), Options());
        return RedirectToPage("./Password", new { mode = "reset", culture = Locale, flow });
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        if (CheckMode() is { } error)
            return error;
        if (Mode == "forgot")
        {
            if (string.IsNullOrWhiteSpace(Email))
                Error(nameof(Email), "Registration.EmailRequired");
            else if (Email.Length > 256 || !new EmailAddressAttribute().IsValid(Email))
                Error(nameof(Email), "Registration.EmailInvalid");
            if (!ModelState.IsValid)
                return Page();
            if (site.ConfirmationPage(Request, Locale) is { } origin)
            {
                var route = Url.Page("./Password", new { mode = "reset", culture = Locale })!;
                await submissions.SubmitAsync(Email!, new Uri(origin, route), cancellationToken);
            }
            Feedback = "Recovery.Sent";
            return Page();
        }

        if (Mode == "change" && (string.IsNullOrEmpty(Current) || Current.Length > 256))
            Error(nameof(Current), "Recovery.CurrentRequired");
        if (NewPassword is not { Length: >= 12 and <= 256 })
            Error(nameof(NewPassword), "Recovery.PasswordLength");
        if (string.IsNullOrEmpty(Confirmation) || Confirmation != NewPassword)
            Error(nameof(Confirmation), "Registration.ConfirmationMismatch");
        if (!ModelState.IsValid)
            return Page();

        var token = Mode == "reset" ? ReadToken() : null;
        var result = Mode == "change" ? await recovery.ChangeAsync(Current!, NewPassword!, cancellationToken)
            : token is null ? PasswordOutcome.InvalidLink : await recovery.ResetAsync(token, NewPassword!, cancellationToken);
        if (result is PasswordOutcome.Changed or PasswordOutcome.InvalidLink)
        {
            if (Mode == "reset")
                Response.Cookies.Delete(CookieName, Options());
            CanSubmit = false;
            Feedback = result == PasswordOutcome.Changed ? "Recovery.Done" : "Recovery.LinkInvalid";
        }
        else
        {
            if (Mode == "change" && result == PasswordOutcome.InvalidCurrent &&
                !(await sessions.ListAsync(cancellationToken)).Any(item => item.IsCurrent))
                return Challenge();
            Error(result == PasswordOutcome.InvalidCurrent ? nameof(Current) : nameof(NewPassword), result switch
            {
                PasswordOutcome.InvalidCurrent => "Recovery.CurrentInvalid",
                PasswordOutcome.SamePassword => "Recovery.SamePassword",
                _ => "Recovery.PasswordLength"
            });
        }
        return Page();
    }

    private IActionResult? CheckMode() => Mode switch
    {
        "forgot" or "reset" => null,
        "change" => User.Identity?.IsAuthenticated == true ? null : Challenge(),
        _ => NotFound()
    };

    private string? ReadToken()
    {
        if (Flow is not { } flow || !Request.Cookies.TryGetValue(CookieName, out var cookie))
            return null;
        try
        {
            var payload = state.Unprotect(cookie);
            return payload.Length == 96 && payload.StartsWith(flow.ToString("N"), StringComparison.Ordinal) ? payload[32..] : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private CookieOptions Options() => new()
    {
        HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, IsEssential = true,
        Path = Request.PathBase + "/Account/Password/reset"
    };

    private void Error(string field, string key) => ModelState.AddModelError(field, text[key]);
}
