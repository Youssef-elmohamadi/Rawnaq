using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Rawnaq.Application.Accounts;
using Rawnaq.Web.Accounts;

namespace Rawnaq.Web.Pages.Account;

[EnableRateLimiting("MerchantTeamAttempts")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AcceptTeamInvitationModel(IMerchantTeam team, IDataProtectionProvider protection,
    RegistrationSite registration) : PageModel
{
    private static readonly TimeSpan StagingLifetime = TimeSpan.FromMinutes(30);
    private static string Locale => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
    [BindProperty(SupportsGet = true)] public string? Flow { get; set; }
    [TempData] public string? Notice { get; set; }
    public LegalDocuments? Documents => registration.Documents;
    public bool HasStagedInvitation => ValidFlow(Flow) && Request.Cookies.ContainsKey(CookieName(Flow!));

    public void OnGet() { }

    public IActionResult OnPostStage(string? token)
    {
        if (token is null || token.Length != 64 || !token.All(Uri.IsHexDigit))
            return RedirectToPage(new { culture = Locale });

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
        if (User.Identity?.IsAuthenticated != true && Documents is { } documents && consent &&
            termsVersion == documents.TermsVersion && privacyVersion == documents.PrivacyVersion &&
            password == confirmation && password is { Length: >= 12 and <= 256 } && !string.IsNullOrWhiteSpace(name))
            details = new MerchantInviteRegistration(name, password, Locale, documents.TermsVersion, documents.PrivacyVersion);

        var result = token is null ? MerchantTeamResult.Invalid : await team.AcceptAsync(token, details, cancellationToken);
        if (result == MerchantTeamResult.Success)
            Response.Cookies.Delete(CookieName(Flow!), new CookieOptions { Path = "/", Secure = true, HttpOnly = true });
        Notice = result == MerchantTeamResult.Success ? "Team.Accepted" : "Team.Result.Invalid";
        return RedirectToPage(new { flow = result == MerchantTeamResult.Success ? null : Flow, culture = Locale });
    }

    private string? ReadToken()
    {
        if (!HasStagedInvitation)
            return null;
        try { return Protector(Flow!).Unprotect(Request.Cookies[CookieName(Flow!)]!); }
        catch (CryptographicException) { return null; }
    }

    private ITimeLimitedDataProtector Protector(string flow) =>
        protection.CreateProtector("Rawnaq.Team.Invitation", flow).ToTimeLimitedDataProtector();

    private static bool ValidFlow(string? flow) => flow is { Length: 32 } && flow.All(Uri.IsHexDigit);
    private static string CookieName(string flow) => "__Host-Rawnaq.Team." + flow;
}
