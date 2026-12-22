using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Rawnaq.Application.Accounts;

namespace Rawnaq.Web.Pages.Account;

[Authorize]
public sealed class SessionsModel(IAccountSessions sessions, IAccountAccess access, TimeProvider clock) : PageModel
{
    public IReadOnlyList<AccountSessionInfo> Sessions { get; private set; } = [];
    [TempData] public string? Notice { get; set; }
    public DateTime Now => clock.GetUtcNow().UtcDateTime;
    public string OtherLocale => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" ? "en" : "ar";
    public static string IsoUtc(DateTime time) => DateTime.SpecifyKind(time, DateTimeKind.Utc)
        .ToString("O", CultureInfo.InvariantCulture);

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        Sessions = await sessions.ListAsync(cancellationToken);
    }

    public Task<IActionResult> OnPostRevokeAllAsync(CancellationToken cancellationToken) =>
        RevokeAsync(null, cancellationToken);

    public Task<IActionResult> OnPostRevokeAsync(Guid id, CancellationToken cancellationToken) =>
        !ModelState.IsValid || id == Guid.Empty
            ? Task.FromResult<IActionResult>(BadRequest())
            : RevokeAsync(id, cancellationToken);

    private async Task<IActionResult> RevokeAsync(Guid? id, CancellationToken cancellationToken)
    {
        var result = await sessions.RevokeAsync(id, cancellationToken);
        if (result != SessionRevocation.SignedOut)
        {
            Notice = result == SessionRevocation.Revoked ? "Validation.SessionEnded" : "Validation.SessionUnavailable";
            return RedirectToPage(new { workspace = Request.Query["workspace"].ToString(), culture = CultureInfo.CurrentUICulture.Name });
        }
        await access.SignOutAsync(cancellationToken);
        return RedirectToPage("/Index", new { culture = CultureInfo.CurrentUICulture.Name });
    }
}
