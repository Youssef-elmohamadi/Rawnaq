using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Rawnaq.Application.Accounts;

namespace Rawnaq.Web.Pages.Account;

[EnableRateLimiting(IdentityAccess.RegistrationAttemptPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ConfirmModel(IRegistration registration, IDataProtectionProvider protection) : PageModel
{
    private const string CookieName = "Rawnaq.EmailConfirmation";
    private readonly ITimeLimitedDataProtector state = protection
        .CreateProtector("Rawnaq.Account.EmailConfirmation.Pending.v1").ToTimeLimitedDataProtector();

    [BindProperty(SupportsGet = true)]
    public Guid? Flow { get; set; }
    public bool? Verified { get; private set; }

    public IActionResult OnGet()
    {
        Response.Headers.CacheControl = "no-store";
        if (Flow is { } completed && TempData.Peek("ConfirmedEmailFlow") as string == completed.ToString("N"))
            Verified = true;
        else if (!ModelState.IsValid || Flow.HasValue && ReadPending() is null)
            Verified = false;
        return Page();
    }

    public IActionResult OnPostStage([FromForm] long userId, [FromForm] string? token)
    {
        Response.Headers.CacheControl = "no-store";
        if (!ModelState.IsValid || userId <= 0 || token is not { Length: > 0 and <= 2048 } ||
            token.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_')))
        {
            Verified = false;
            return Page();
        }

        var flow = Guid.NewGuid();
        var payload = FormattableString.Invariant($"{flow:N}.{userId}.{token}");
        Response.Cookies.Append(CookieName, state.Protect(payload, TimeSpan.FromHours(24)), PendingCookie());
        return RedirectToPage("./Confirm", new { culture = CultureInfo.CurrentUICulture.Name, flow });
    }

    public async Task OnPostAsync(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        var pending = ModelState.IsValid ? ReadPending() : null;
        if (pending is { } confirmation)
        {
            Response.Cookies.Delete(CookieName, PendingCookie());
            Verified = await registration.ConfirmAsync(confirmation.UserId, confirmation.Token, cancellationToken);
            if (Verified == true && Flow is { } completed)
                TempData["ConfirmedEmailFlow"] = completed.ToString("N");
        }
        else
        {
            Verified = false;
        }
    }

    private (long UserId, string Token)? ReadPending()
    {
        if (Flow is not { } flow || !Request.Cookies.TryGetValue(CookieName, out var protectedValue))
            return null;
        try
        {
            var parts = state.Unprotect(protectedValue).Split('.', 3);
            if (parts.Length == 3 && parts[0] == flow.ToString("N") &&
                long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
                return (userId, parts[2]);
        }
        catch (CryptographicException)
        {
            // Invalid, expired, or issued with a key that is no longer usable.
        }

        return null;
    }

    private CookieOptions PendingCookie() => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        IsEssential = true,
        Path = Request.PathBase.Add("/Account/Confirm")
    };
}
