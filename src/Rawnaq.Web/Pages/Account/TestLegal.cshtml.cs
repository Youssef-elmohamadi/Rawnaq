using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Rawnaq.Web.Accounts;

namespace Rawnaq.Web.Pages.Account;

public sealed class TestLegalModel(RegistrationSite registration) : PageModel
{
    public string TitleKey { get; private set; } = "";

    public IActionResult OnGet(string? document)
    {
        if (!registration.TestDocumentsAvailable || document is not ("terms" or "privacy"))
            return NotFound();

        TitleKey = document == "terms" ? "Registration.Terms" : "Registration.Privacy";
        return Page();
    }
}
