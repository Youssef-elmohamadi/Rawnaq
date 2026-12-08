using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Rawnaq.Web.Localization;

namespace Rawnaq.Web.Pages;

public sealed class IndexModel : PageModel
{
    [BindProperty]
    [Required(ErrorMessage = "Validation.Required")]
    [StringLength(80, ErrorMessage = "Validation.MaxLength")]
    public string? DisplayName { get; set; }

    public bool ValidationSucceeded { get; private set; }

    public IActionResult OnPostLanguage(string? culture)
    {
        if (culture is null || !SiteLanguage.IsSupported(culture))
            return RedirectToPage();

        Response.Cookies.Append(
            CookieRequestCultureProvider.DefaultCookieName,
            CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(culture)),
            new CookieOptions
            {
                HttpOnly = true,
                Secure = Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                IsEssential = true,
                MaxAge = TimeSpan.FromDays(365)
            });

        return RedirectToPage();
    }

    public IActionResult OnPostValidate()
    {
        ValidationSucceeded = ModelState.IsValid;
        return Page();
    }
}
