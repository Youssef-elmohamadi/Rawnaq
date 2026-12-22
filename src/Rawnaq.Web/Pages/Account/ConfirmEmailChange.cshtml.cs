using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Rawnaq.Application.Accounts;

namespace Rawnaq.Web.Pages.Account;

[EnableRateLimiting("AccountSettingsAttempts")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ConfirmEmailChangeModel(IAccountSettings settings, IDataProtectionProvider protection) : PageModel
{
    private const string CookieName = "__Host-Rawnaq.EmailChange";
    private static readonly TimeSpan StageLifetime = TimeSpan.FromMinutes(30);
    private static string Locale => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
    [BindProperty(SupportsGet = true)] public string? Flow { get; set; }
    [TempData] public string? Feedback { get; set; }
    public bool HasProof => ReadProof() is not null;

    public void OnGet()
    {
        if (Flow != null && !HasProof) Feedback = "Validation.EmailLinkInvalid";
    }

    public IActionResult OnPostStage([FromForm] string? token)
    {
        if (token is not { Length: 64 } || !token.All(char.IsAsciiHexDigit))
        {
            Feedback = "Validation.EmailLinkInvalid";
            return RedirectToPage(new { culture = Locale });
        }
        var flow = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        Response.Cookies.Append(CookieName, Protector(flow).Protect(token, StageLifetime), Cookie(StageLifetime));
        return RedirectToPage(new { flow, culture = Locale });
    }

    public async Task<IActionResult> OnPostConfirmAsync(CancellationToken cancellationToken)
    {
        var proof = ReadProof();
        var result = proof is null ? AccountSettingResult.Invalid : await settings.ConfirmEmailAsync(proof, cancellationToken);
        Response.Cookies.Delete(CookieName, Cookie(null));
        Feedback = result == AccountSettingResult.Success ? "Settings.EmailChanged" : "Validation.EmailLinkInvalid";
        return RedirectToPage(new { culture = Locale });
    }

    private string? ReadProof()
    {
        if (Flow is not { Length: 32 } || !Flow.All(char.IsAsciiHexDigit) ||
            !Request.Cookies.TryGetValue(CookieName, out var protectedProof))
            return null;
        try { return Protector(Flow).Unprotect(protectedProof); }
        catch (CryptographicException) { return null; }
    }

    private ITimeLimitedDataProtector Protector(string flow) =>
        protection.CreateProtector("Rawnaq.Account.EmailChange", flow).ToTimeLimitedDataProtector();

    private static CookieOptions Cookie(TimeSpan? maxAge) =>
        new() { Path = "/", HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax, MaxAge = maxAge };
}
