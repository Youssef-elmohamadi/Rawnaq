using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using QRCoder;
using Rawnaq.Application.Accounts;

namespace Rawnaq.Web.Pages.Account;

[EnableRateLimiting("TwoFactorAttempts")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class TwoFactorModel(ITwoFactor factors) : PageModel
{
    private static string Locale => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
    [BindProperty(SupportsGet = true)] public bool Staff { get; set; }
    public TwoFactorStatus? Status { get; private set; }
    public TwoFactorSetup? Setup { get; private set; }
    public IReadOnlyList<string>? Codes { get; private set; }
    public string? Message { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
        return Status is null ? SignInPage() : Page();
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
        if (await factors.StartAsync(password ?? "", enrollmentCode?.Trim() ?? "", cancellationToken))
            return RedirectToPage(new { culture = Locale, Staff });
        return await FailureAsync(cancellationToken);
    }

    public async Task<IActionResult> OnPostFinishAsync(string? code, CancellationToken cancellationToken)
    {
        var status = await factors.StatusAsync(cancellationToken);
        Codes = await factors.FinishAsync(code ?? "", cancellationToken);
        if (Codes is null)
            return await FailureAsync(cancellationToken);
        Staff = status?.Staff ?? Staff;
        return Page();
    }

    public async Task<IActionResult> OnPostRegenerateAsync(string? password, string? code, CancellationToken cancellationToken)
    {
        Codes = await factors.RegenerateAsync(password ?? "", code ?? "", cancellationToken);
        if (Codes is null)
            return await FailureAsync(cancellationToken);
        Staff = (await factors.StatusAsync(cancellationToken))?.Staff ?? Staff;
        return Page();
    }

    public async Task<IActionResult> OnPostDisableAsync(string? password, string? code, CancellationToken cancellationToken) =>
        await factors.DisableAsync(password ?? "", code ?? "", cancellationToken) ? SignInPage() : await FailureAsync(cancellationToken);

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        Status = await factors.StatusAsync(cancellationToken);
        Setup = await factors.SetupAsync(cancellationToken);
        Staff = Status?.Staff ?? Staff;
    }

    private async Task<IActionResult> FailureAsync(CancellationToken cancellationToken)
    {
        ModelState.Clear();
        Message = "Mfa.Rejected";
        await LoadAsync(cancellationToken);
        return Status is null ? SignInPage() : Page();
    }

    private IActionResult SignInPage() =>
        RedirectToPage(Staff ? "/Admin/Login" : "/Account/Login", new { culture = Locale });
}
