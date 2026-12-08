using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Rawnaq.Application.Accounts;

namespace Rawnaq.Web.Pages;

public sealed class PreferencesModel(IAccountSettings settings) : PageModel
{
    public IActionResult OnGet() => NotFound();

    public async Task<IActionResult> OnPostAsync(string? theme, string? returnUrl, CancellationToken cancellationToken)
    {
        if (theme is "light" or "dark" or "system")
        {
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
        }

        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToPage("/Index");
    }
}
