using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Rawnaq.Web.Localization;

namespace Rawnaq.Web.Accounts;

internal static class FormValidation
{
    internal static string? Name(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "Registration.NameRequired" :
        value.Length > 160 || value.Any(char.IsControl) ? "Validation.DisplayName" : null;

    internal static string? Email(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "Registration.EmailRequired" :
        value.Length > 256 || value.Any(char.IsControl) || !new EmailAddressAttribute().IsValid(value.Trim())
            ? "Registration.EmailInvalid" : null;

    internal static string? Code(string? code) =>
        string.IsNullOrEmpty(code) ? "Login.CodeRequired" :
        code.Length != 6 || !code.All(char.IsAsciiDigit) ? "Login.CodeFormat" : null;

    internal static void Issue(this ModelStateDictionary state, string field, string? key, UiText text)
    {
        if (key != null) state.AddModelError(field, text[key]);
    }

    internal static void CheckProof(this ModelStateDictionary state, string scope, string? password,
        string? code, bool mfa, UiText text)
    {
        if (string.IsNullOrEmpty(password) || password.Length > 1024)
            state.AddModelError(scope + ".password", text["Recovery.CurrentRequired"]);
        if (mfa) state.Issue(scope + ".code", Code(code), text);
    }
}
