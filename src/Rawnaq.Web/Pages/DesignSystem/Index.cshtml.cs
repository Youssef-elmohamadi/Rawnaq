using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Rawnaq.Web.Pages.DesignSystem;

public sealed class IndexModel(IWebHostEnvironment environment) : PageModel
{
    private bool CanPreview => environment.IsDevelopment() || environment.IsEnvironment("Testing");

    [BindProperty]
    [Required(ErrorMessage = "Validation.Required")]
    [StringLength(80, ErrorMessage = "Validation.MaxLength")]
    public string? DisplayName { get; set; }

    public string PreviewLayout { get; private set; } = "_PublicLayout";
    public string TitleKey { get; private set; } = "Ui.Components";
    public int PageNumber { get; private set; }
    public bool Validated { get; private set; }

    public IActionResult OnGet(string? shell, int number = 1)
    {
        if (!CanPreview)
            return NotFound();

        (PreviewLayout, TitleKey) = shell switch
        {
            "public" => ("_PublicLayout", "Ui.Public"),
            "auth" => ("_AuthenticationLayout", "Ui.Authentication"),
            "customer" => ("_CustomerLayout", "Ui.Customer"),
            "admin" => ("_AdministrationLayout", "Ui.Administration"),
            _ => ("_PublicLayout", "Ui.Components")
        };
        PageNumber = Math.Clamp(number, 1, 3);
        return Page();
    }

    public IActionResult OnPost()
    {
        if (!CanPreview)
            return NotFound();

        PageNumber = 1;
        Validated = ModelState.IsValid;
        return Page();
    }
}
