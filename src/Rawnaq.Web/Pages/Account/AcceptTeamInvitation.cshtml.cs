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

[EnableRateLimiting("MerchantTeamAttempts")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AcceptTeamInvitationModel(IMerchantTeam team, IDataProtectionProvider protection,
    RegistrationSite registration, UiText text) : PageModel
{
    private static readonly TimeSpan StagingLifetime = TimeSpan.FromMinutes(30);
    private static string Locale => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
    [BindProperty(SupportsGet = true)] public string? Flow { get; set; }
    [TempData] public string? Notice { get; set; }
    public LegalDocuments? Documents => registration.Documents;
    public bool HasStagedInvitation => ReadToken() is not null;

    public string? EnteredName { get; private set; }

    public void OnGet()
    {
        if (Flow != null && ReadToken() is null) Notice = "Validation.InvitationInvalid";
    }

    public IActionResult OnPostStage([FromForm] string? token)
    {
        if (token is null || token.Length != 64 || !token.All(Uri.IsHexDigit))
        {
            Notice = "Validation.InvitationInvalid";
            return RedirectToPage(new { culture = Locale });
        }

        var flow = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var protectedToken = Protector(flow).Protect(token, StagingLifetime);
        Response.Cookies.Append(CookieName(flow), protectedToken, new CookieOptions
        {
            Secure = true, HttpOnly = true, SameSite = SameSiteMode.Lax, Path = "/", MaxAge = StagingLifetime
        });
        return RedirectToPage(new { flow, culture = Locale });
    }

    public async Task<IActionResult> OnPostAcceptAsync(string? name, string? password, string? confirmation,
        bool consent, string? termsVersion, string? privacyVersion, CancellationToken cancellationToken)
    {
        var token = ReadToken();
        MerchantInviteRegistration? details = null;
        if (token != null && User.Identity?.IsAuthenticated != true)
        {
            EnteredName = name;
            ModelState.Issue("name", FormValidation.Name(name), text);
            if (string.IsNullOrWhiteSpace(password) || password.Length is < 12 or > 256 || password.Any(char.IsControl))
                ModelState.Issue("password", "Validation.NewPassword", text);
            if (string.IsNullOrEmpty(confirmation) || confirmation != password)
                ModelState.Issue("confirmation", "Registration.ConfirmationMismatch", text);
            var documents = Documents;
            if (!consent || documents == null || termsVersion != documents.TermsVersion || privacyVersion != documents.PrivacyVersion)
                ModelState.Issue("consent", "Team.ConsentRequired", text);
            if (!ModelState.IsValid || documents is null) return Page();
            details = new MerchantInviteRegistration(name!.Trim(), password!, Locale, documents.TermsVersion, documents.PrivacyVersion);
        }
        var result = token is null ? MerchantTeamResult.Invalid : await team.AcceptAsync(token, details, cancellationToken);
        if (result == MerchantTeamResult.Success)
            Response.Cookies.Delete(CookieName(Flow!), new CookieOptions { Path = "/", Secure = true, HttpOnly = true });
        Notice = result == MerchantTeamResult.Success ? "Team.Accepted" : "Team.Result.Invalid";
        return RedirectToPage(new { flow = result == MerchantTeamResult.Success || token is null ? null : Flow, culture = Locale });
    }

    private string? ReadToken()
    {
        if (!ValidFlow(Flow) || !Request.Cookies.TryGetValue(CookieName(Flow!), out var cookie))
            return null;
        try { return Protector(Flow!).Unprotect(cookie); }
        catch (CryptographicException) { return null; }
    }

    private ITimeLimitedDataProtector Protector(string flow) =>
        protection.CreateProtector("Rawnaq.Team.Invitation", flow).ToTimeLimitedDataProtector();

    private static bool ValidFlow(string? flow) => flow is { Length: 32 } && flow.All(Uri.IsHexDigit);
    private static string CookieName(string flow) => "__Host-Rawnaq.Team." + flow;
}
