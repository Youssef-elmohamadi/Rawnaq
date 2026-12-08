using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Rawnaq.Application.Accounts;
using Rawnaq.Web.Accounts;

namespace Rawnaq.Web.Pages.Account;

[EnableRateLimiting(IdentityAccess.RegistrationAttemptPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ResendModel(RegistrationSite site, IRegistration registration) : PageModel
{
    [BindProperty, Required(ErrorMessage = "Registration.EmailRequired"),
     EmailAddress(ErrorMessage = "Registration.EmailInvalid"), StringLength(256, ErrorMessage = "Registration.EmailLength")]
    public string Email { get; set; } = "";

    public IActionResult OnGet() => site.Documents is null ? NotFound() : Page();

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        var locale = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        var confirmation = site.ConfirmationPage(Request, locale);
        if (site.Documents is null || confirmation is null)
            return NotFound();
        if (!ModelState.IsValid)
            return Page();

        await registration.ResendAsync(Email, confirmation, cancellationToken);
        return RedirectToPage("./CheckEmail", new { culture = locale });
    }
}
