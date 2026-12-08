using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Rawnaq.Web.Pages.Account;

public sealed class TestLegalModel(IWebHostEnvironment environment, IConfiguration configuration) : PageModel
{
    public IActionResult OnGet(string? document) =>
        (environment.IsEnvironment("Testing") ||
         (environment.IsDevelopment() && configuration.GetValue<bool>("Registration:UseDevelopmentLegal"))) &&
        document is "terms" or "privacy" ? Page() : NotFound();
}
