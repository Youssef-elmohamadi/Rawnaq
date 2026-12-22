using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Billing;
using Rawnaq.Web.Localization;

namespace Rawnaq.Web.Pages.Account.Billing;

[Authorize(Policy = IdentityAccess.ActiveMerchantPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(9 * 1024 * 1024)]
[RequestFormLimits(MultipartBodyLengthLimit = 9 * 1024 * 1024)]
public sealed class PurchaseModel(IMerchantBilling billing, UiText text) : PageModel
{
    public WalletView Wallet { get; private set; } = null!;
    public IReadOnlyList<CreditPackage> Packages { get; private set; } = [];
    public IReadOnlyList<PaymentChannel> Channels { get; private set; } = [];
    public Guid Operation { get; private set; } = Guid.NewGuid();
    public string? PaymentReference { get; private set; }
    public string? PackageSelection { get; private set; }
    public string? ChannelSelection { get; private set; }
    public string Culture => CultureInfo.CurrentUICulture.Name;
    [TempData] public string? BillingNotice { get; set; }

    public async Task<IActionResult> OnGetAsync([FromRoute] long tenantId, CancellationToken token) =>
        await LoadAsync(tenantId, token) ? Page() : NotFound();

    public async Task<IActionResult> OnPostAsync([FromRoute] long tenantId, string? package, string? channel, Guid operation,
        string? paymentReference, IFormFile? receipt, CancellationToken token)
    {
        Operation = operation == Guid.Empty ? Guid.NewGuid() : operation;
        PaymentReference = paymentReference;
        PackageSelection = package;
        ChannelSelection = channel;
        if (!await LoadAsync(tenantId, token)) return NotFound();
        if (!Selection(package, out var packageId, out var packageVersion)) ModelState.AddModelError("Package", text["Billing.PackageUnavailable"]);
        if (!Selection(channel, out var channelId, out var channelVersion)) ModelState.AddModelError("Channel", text["Billing.ChannelUnavailable"]);
        if (!ModelState.IsValid) return Page();
        await using var stream = receipt?.OpenReadStream();
        var result = await billing.RequestAsync(tenantId, new(packageId, packageVersion, channelId, channelVersion, paymentReference, operation),
            stream is null ? null : new(receipt!.FileName, stream), token);
        if (result.Error == "Billing.Forbidden") return NotFound();
        if (!result.Succeeded)
        {
            ModelState.AddModelError(result.Field ?? "", text[result.Error!]);
            return Page();
        }
        BillingNotice = "Billing.PurchaseRequested";
        return RedirectToPage("./Wallet", new { tenantId, tab = "purchases", culture = Culture });
    }

    private async Task<bool> LoadAsync(long workspace, CancellationToken token)
    {
        if (await billing.WalletAsync(workspace, token) is not { Access.Purchase: true } wallet) return false;
        Wallet = wallet;
        Packages = await billing.PackagesAsync(workspace, token);
        Channels = await billing.ChannelsAsync(workspace, token);
        return true;
    }

    public static string Choice(long id, Guid version) => FormattableString.Invariant($"{id}:{version:N}");

    private static bool Selection(string? value, out long id, out Guid version)
    {
        id = 0;
        version = Guid.Empty;
        var parts = value?.Split(':', 2);
        return parts is { Length: 2 } && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out id) &&
            Guid.TryParseExact(parts[1], "N", out version) && id > 0;
    }
}
