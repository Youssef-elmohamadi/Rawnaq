using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Rawnaq.Application.Accounts;
using Rawnaq.Web.Presentation;

namespace Rawnaq.Web.Pages;

public sealed class PreferencesModel(IAccountSettings settings) : PageModel
{
    public IActionResult OnGet() => NotFound();

    public async Task<IActionResult> OnPostAsync(string? theme, string? returnUrl, CancellationToken cancellationToken)
    {
        if (theme is not ("light" or "dark" or "system")) return BadRequest();

        if (User.Identity?.IsAuthenticated == true && !await settings.SetThemeAsync(theme, cancellationToken))
            return Forbid();
        Response.Cookies.Append("Rawnaq.Theme", theme, new CookieOptions
        {
            HttpOnly = true,
            Secure = Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            IsEssential = true,
            MaxAge = TimeSpan.FromDays(365)
        });

        var destination = NavigationUrls.Local(Request, returnUrl);
        return Url.IsLocalUrl(destination) ? LocalRedirect(destination!) : RedirectToPage("/Index");
    }
}
