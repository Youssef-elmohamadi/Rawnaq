using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Rawnaq.Application.Accounts;
using Rawnaq.Web.Localization;
using Rawnaq.Web.Presentation;

namespace Rawnaq.Web.Accounts;

public abstract class SignInPage(LoginPortal portal) : PageModel
{
    public bool IsStaff => portal == LoginPortal.Staff;
    public string Locale => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
    public string OtherLocale => Locale == "ar" ? "en" : "ar";
    protected LoginPortal Portal => portal;
    protected string LoginPage => IsStaff ? "/Admin/Login" : "/Account/Login";
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    protected IActionResult Destination() =>
        RedirectToPage("/Account/Home", new { culture = Locale, returnUrl = ReturnUrl });

    protected void KeepLocalReturnUrl()
    {
        var destination = Url.IsLocalUrl(ReturnUrl) ? NavigationUrls.Local(Request, ReturnUrl, false) : null;
        if (destination != ReturnUrl)
        {
            ReturnUrl = destination;
            ModelState.Remove(nameof(ReturnUrl));
        }
    }
}

[EnableRateLimiting(IdentityAccess.LoginAttemptPolicy)]
public abstract class LoginPageModel(LoginPortal portal, IAccountAccess access, RegistrationSite registration, UiText text)
    : SignInPage(portal)
{
    [BindProperty] public LoginInput Input { get; set; } = new();
    public bool CanRegister => !IsStaff && registration.Documents is not null;

    public void OnGet()
    {
        Response.Headers.CacheControl = "no-store";
        KeepLocalReturnUrl();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        KeepLocalReturnUrl();
        if (!ModelState.IsValid)
            return Page();

        var result = await access.SignInAsync(Portal, Input.Email, Input.Password, Input.Remember, cancellationToken);
        Input.Password = "";
        if (result == LoginOutcome.SignedIn)
            return Destination();
        if (result == LoginOutcome.StaffEnrollment)
            return RedirectToPage("/Account/TwoFactor", new { culture = Locale, staff = true });
        if (result == LoginOutcome.Challenge)
            return RedirectToPage(IsStaff ? "/Admin/Challenge" : "/Account/Challenge",
                new { culture = Locale, returnUrl = ReturnUrl });

        ModelState.AddModelError(string.Empty, text["Login.Rejected"]);
        return Page();
    }

    public sealed class LoginInput
    {
        [Required(ErrorMessage = "Registration.EmailRequired"), EmailAddress(ErrorMessage = "Registration.EmailInvalid"),
         StringLength(256, ErrorMessage = "Registration.EmailLength")]
        public string Email { get; set; } = "";

        [Required(ErrorMessage = "Registration.PasswordRequired"), StringLength(256, ErrorMessage = "Login.PasswordLength")]
        public string Password { get; set; } = "";

        public bool Remember { get; set; }
    }
}

[EnableRateLimiting(IdentityAccess.LoginAttemptPolicy)]
public abstract class ChallengePageModel(LoginPortal portal, IAccountAccess access, UiText text) : SignInPage(portal)
{
    [BindProperty, Required(ErrorMessage = "Login.CodeRequired"),
     RegularExpression("[0-9]{6}", ErrorMessage = "Login.CodeFormat")]
    public string Code { get; set; } = "";

    public bool Recovering { get; private set; }

    private IActionResult Expired()
    {
        TempData["ChallengeExpired"] = true;
        return RedirectToPage(LoginPage, new { culture = Locale, returnUrl = ReturnUrl });
    }

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        KeepLocalReturnUrl();
        return await access.HasChallengeAsync(Portal, cancellationToken)
            ? Page() : Expired();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        KeepLocalReturnUrl();
        if (ModelState.IsValid)
        {
            if (await access.CompleteChallengeAsync(Portal, Code, cancellationToken))
                return Destination();
            if (!await access.HasChallengeAsync(Portal, cancellationToken))
                return Expired();
            ModelState.AddModelError(nameof(Code), text["Login.ChallengeRejected"]);
        }
        Code = "";
        return Page();
    }

    public async Task<IActionResult> OnPostRecoverAsync(string? recoveryCode, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        KeepLocalReturnUrl();
        Recovering = true;
        ModelState.Remove(nameof(Code));
        if (string.IsNullOrWhiteSpace(recoveryCode) || recoveryCode.Length > 64)
        {
            ModelState.AddModelError("recoveryCode", text["Mfa.Required"]);
            return Page();
        }
        if (ModelState.IsValid && await access.StartRecoveryAsync(Portal, recoveryCode, cancellationToken))
            return RedirectToPage("/Account/TwoFactor", new { culture = Locale, staff = IsStaff });
        if (!await access.HasChallengeAsync(Portal, cancellationToken))
            return Expired();
        ModelState.AddModelError("recoveryCode", text["Validation.RecoveryCode"]);
        return Page();
    }
}
