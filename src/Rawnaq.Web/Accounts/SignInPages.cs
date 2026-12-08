using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Rawnaq.Application.Accounts;
using Rawnaq.Web.Localization;

namespace Rawnaq.Web.Accounts;

public abstract class SignInPage(LoginPortal portal) : PageModel
{
    public bool IsStaff => portal == LoginPortal.Staff;
    public string Locale => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
    public string OtherLocale => Locale == "ar" ? "en" : "ar";
    protected LoginPortal Portal => portal;
    protected string LoginPage => IsStaff ? "/Admin/Login" : "/Account/Login";
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    protected IActionResult Destination() => Url.IsLocalUrl(ReturnUrl) && ReturnUrl!.Length <= 2048
        ? LocalRedirect(ReturnUrl)
        : RedirectToPage(IsStaff ? "/Admin/Index" : "/Account/Sessions", new { culture = Locale });

    protected void KeepLocalReturnUrl()
    {
        if (!Url.IsLocalUrl(ReturnUrl) || ReturnUrl!.Length > 2048)
        {
            ReturnUrl = null;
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

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        KeepLocalReturnUrl();
        return await access.HasChallengeAsync(Portal, cancellationToken)
            ? Page() : RedirectToPage(LoginPage, new { culture = Locale });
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
                return RedirectToPage(LoginPage, new { culture = Locale });
            ModelState.AddModelError(string.Empty, text["Login.ChallengeRejected"]);
        }
        Code = "";
        return Page();
    }

    public async Task<IActionResult> OnPostRecoverAsync(string? recoveryCode, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        KeepLocalReturnUrl();
        ModelState.Clear();
        if (recoveryCode is { Length: <= 64 } && await access.StartRecoveryAsync(Portal, recoveryCode, cancellationToken))
            return RedirectToPage("/Account/TwoFactor", new { culture = Locale, staff = IsStaff });
        if (!await access.HasChallengeAsync(Portal, cancellationToken))
            return RedirectToPage(LoginPage, new { culture = Locale });
        ModelState.AddModelError(string.Empty, text["Mfa.Rejected"]);
        return Page();
    }
}
