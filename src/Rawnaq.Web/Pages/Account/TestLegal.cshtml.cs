using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Rawnaq.Web.Pages.Account;

public sealed class TestLegalModel(IWebHostEnvironment environment) : PageModel
{
    public IActionResult OnGet(string? document) =>
        environment.IsEnvironment("Testing") && document is "terms" or "privacy" ? Page() : NotFound();
}
