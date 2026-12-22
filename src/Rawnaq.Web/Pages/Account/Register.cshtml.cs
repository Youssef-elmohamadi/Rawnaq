using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Rawnaq.Application.Accounts;
using Rawnaq.Web.Accounts;
using Rawnaq.Web.Localization;

namespace Rawnaq.Web.Pages.Account;

[EnableRateLimiting(IdentityAccess.RegistrationAttemptPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class RegisterModel(RegistrationSite site, IRegistration registration, UiText text) : PageModel
{
    [BindProperty] public RegistrationInput Input { get; set; } = new();
    public LegalDocuments Documents => site.Documents!;

    public IActionResult OnGet() => site.Documents is null ? NotFound() : Page();

    public async Task<IActionResult> OnPostAsync(string? termsVersion, string? privacyVersion, CancellationToken cancellationToken)
    {
        var documents = site.Documents;
        var locale = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        var confirmation = site.ConfirmationPage(Request, locale);
        if (documents is null || confirmation is null)
            return NotFound();

        if (termsVersion != documents.TermsVersion || privacyVersion != documents.PrivacyVersion)
        {
            ModelState.Remove("Input.AcceptTerms");
            ModelState.Remove("Input.AcceptPrivacy");
            Input.AcceptTerms = Input.AcceptPrivacy = false;
        }
        if (!Input.AcceptTerms)
            ModelState.AddModelError("Input.AcceptTerms", text["Registration.TermsRequired"]);
        if (!Input.AcceptPrivacy)
            ModelState.AddModelError("Input.AcceptPrivacy", text["Registration.PrivacyRequired"]);

        if (!ModelState.IsValid)
        {
            Input.Password = "";
            Input.Confirmation = "";
            return Page();
        }

        var outcome = await registration.RegisterAsync(new MerchantRegistration(Input.Name, Input.Email, Input.Password, locale,
            documents.TermsVersion, documents.PrivacyVersion), confirmation, cancellationToken);
        if (outcome != RegistrationOutcome.Accepted)
        {
            var (field, message) = outcome switch
            {
                RegistrationOutcome.InvalidName => ("Input.Name", "Validation.DisplayName"),
                RegistrationOutcome.InvalidEmail => ("Input.Email", "Registration.EmailInvalid"),
                RegistrationOutcome.InvalidPassword => ("Input.Password", "Validation.NewPassword"),
                _ => (string.Empty, "Validation.SaveFailed")
            };
            ModelState.AddModelError(field, text[message]);
            Input.Password = Input.Confirmation = "";
            return Page();
        }
        return RedirectToPage("./CheckEmail", new { culture = locale });
    }

    public sealed class RegistrationInput
    {
        [Required(ErrorMessage = "Registration.NameRequired"), StringLength(160, ErrorMessage = "Registration.NameLength")]
        public string Name { get; set; } = "";

        [Required(ErrorMessage = "Registration.EmailRequired"), EmailAddress(ErrorMessage = "Registration.EmailInvalid"),
         StringLength(256, ErrorMessage = "Registration.EmailLength")]
        public string Email { get; set; } = "";

        [Required(ErrorMessage = "Registration.PasswordRequired"),
         StringLength(256, MinimumLength = 12, ErrorMessage = "Registration.PasswordLength")]
        public string Password { get; set; } = "";

        [Required(ErrorMessage = "Registration.ConfirmationRequired"),
         Compare(nameof(Password), ErrorMessage = "Registration.ConfirmationMismatch")]
        public string Confirmation { get; set; } = "";

        public bool AcceptTerms { get; set; }
        public bool AcceptPrivacy { get; set; }
    }
}
