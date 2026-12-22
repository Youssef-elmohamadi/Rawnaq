using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using QRCoder;
using Rawnaq.Web.Accounts;
using Rawnaq.Web.Localization;
using Rawnaq.Application.Accounts;

namespace Rawnaq.Web.Pages.Account;

[EnableRateLimiting("TwoFactorAttempts")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class TwoFactorModel(ITwoFactor factors, UiText text) : PageModel
{
    private static string Locale => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
    [BindProperty(SupportsGet = true)] public bool Staff { get; set; }
    public TwoFactorStatus? Status { get; private set; }
    public TwoFactorSetup? Setup { get; private set; }
    public IReadOnlyList<string>? Codes { get; private set; }
    public bool Regenerated { get; private set; }
    public string? Message { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
        return Status is null ? Expired() : Page();
    }

    public async Task<IActionResult> OnGetQrAsync(CancellationToken cancellationToken)
    {
        var setup = await factors.SetupAsync(cancellationToken);
        if (setup is null)
            return NotFound();
        var address = Uri.EscapeDataString(setup.Address);
        var uri = $"otpauth://totp/Rawnaq:{address}?secret={Uri.EscapeDataString(setup.Key)}&issuer=Rawnaq&algorithm=SHA1&digits=6&period=30";
        return File(PngByteQRCodeHelper.GetQRCode(uri, QRCodeGenerator.ECCLevel.M, 6), "image/png");
    }

    public async Task<IActionResult> OnPostStartAsync(string? password, string? enrollmentCode, CancellationToken cancellationToken)
    {
        var status = await factors.StatusAsync(cancellationToken);
        if (status is null) return Expired();
        if (status.RequiresEnrollmentCode && (enrollmentCode?.Trim() is not { Length: 32 } entry || !entry.All(char.IsAsciiHexDigit)))
            ModelState.Issue("factor.enrollmentCode", "Mfa.StaffEnrollmentRequired", text);
        else if (!status.RequiresEnrollmentCode && !status.Restricted)
            ModelState.CheckProof("factor", password, null, false, text);
        if (!ModelState.IsValid) return await FailureAsync(cancellationToken);
        if (await factors.StartAsync(password ?? "", enrollmentCode?.Trim() ?? "", cancellationToken))
            return RedirectToPage(new { workspace = Request.Query["workspace"].ToString(), culture = Locale, Staff });
        return await FailureAsync(cancellationToken);
    }

    public async Task<IActionResult> OnPostFinishAsync(string? code, CancellationToken cancellationToken)
    {
        var status = await factors.StatusAsync(cancellationToken);
        ModelState.Issue("factor.code", FormValidation.Code(code), text);
        if (!ModelState.IsValid) return await FailureAsync(cancellationToken);
        Codes = await factors.FinishAsync(code ?? "", cancellationToken);
        if (Codes is null)
            return await FailureAsync(cancellationToken);
        Staff = status?.Staff ?? Staff;
        return Page();
    }

    public async Task<IActionResult> OnPostRegenerateAsync(string? password, string? code, CancellationToken cancellationToken)
    {
        ModelState.CheckProof("factor", password, code, true, text);
        if (!ModelState.IsValid) return await FailureAsync(cancellationToken);
        Codes = await factors.RegenerateAsync(password ?? "", code ?? "", cancellationToken);
        if (Codes is null)
        {
            ModelState.Issue("", "Validation.ProofFailed", text);
            return await FailureAsync(cancellationToken);
        }
        Regenerated = true;
        Staff = (await factors.StatusAsync(cancellationToken))?.Staff ?? Staff;
        return Page();
    }

    public async Task<IActionResult> OnPostDisableAsync(string? password, string? code, CancellationToken cancellationToken)
    {
        ModelState.CheckProof("factor", password, code, true, text);
        if (!ModelState.IsValid || !await factors.DisableAsync(password!, code!, cancellationToken))
            return await FailureAsync(cancellationToken);
        TempData["MfaDisabled"] = true;
        return SignInPage();
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        Status = await factors.StatusAsync(cancellationToken);
        Setup = await factors.SetupAsync(cancellationToken);
        Staff = Status?.Staff ?? Staff;
    }

    private async Task<IActionResult> FailureAsync(CancellationToken cancellationToken)
    {
        if (ModelState.IsValid) Message = "Mfa.Rejected";
        await LoadAsync(cancellationToken);
        return Status is null ? Expired() : Page();
    }

    private IActionResult Expired()
    {
        TempData["ChallengeExpired"] = true;
        return SignInPage();
    }

    private IActionResult SignInPage() =>
        RedirectToPage(Staff ? "/Admin/Login" : "/Account/Login", new { culture = Locale });
}
