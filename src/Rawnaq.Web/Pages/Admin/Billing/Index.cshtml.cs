using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Billing;
using Rawnaq.Domain.Billing;
using Rawnaq.Web.Accounts;
using Rawnaq.Web.Localization;

namespace Rawnaq.Web.Pages.Admin.Billing;

public sealed record FinanceField(string Name, string Label, object? Value = null, string Type = "text", string? Step = null);

[Authorize(Policy = IdentityAccess.StaffMfaPolicy)]
[EnableRateLimiting(PlatformAccess.AttemptPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class IndexModel(IFinanceAdministration finance, IPlatformStaffAccess access, UiText text) : PageModel
{
    public static readonly string[] Sections = ["wallets", "ledger", "purchases", "adjustments", "packages", "pricing", "history", "trial", "channels"];
    public string Section { get; private set; } = "wallets";
    public IReadOnlyList<string> Navigation { get; private set; } = [];
    public BillingPage<WorkspaceWallet>? Wallets { get; private set; }
    public BillingPage<CreditEntry>? Ledger { get; private set; }
    public BillingPage<PurchaseView>? Purchases { get; private set; }
    public PurchaseView? Purchase { get; private set; }
    public IReadOnlyList<CreditPackage> Packages { get; private set; } = [];
    public IReadOnlyList<PaymentChannel> Channels { get; private set; } = [];
    public BillingPage<RateView>? RatePage { get; private set; }
    public IReadOnlyList<RateView> Rates => RatePage?.Items ?? [];
    public BillingQuery Query { get; private set; } = new();
    public BillingService? Service { get; private set; }
    public long? Edit { get; private set; }
    public bool Verified { get; private set; }
    public bool MayWrite { get; private set; }
    public bool MayReadEvidence { get; private set; }
    public Guid AdjustmentKey { get; private set; } = Guid.NewGuid();
    public string Culture => CultureInfo.CurrentUICulture.Name;
    [TempData] public string? FinanceNotice { get; set; }

    public async Task<IActionResult> OnGetAsync([FromRoute] string? section, long? id, BillingService? service, string? search,
        DateOnly? from, DateOnly? through, CreditKind? kind, PurchaseStatus? status, int p, bool oldest, long? workspace, CancellationToken token)
    {
        Query = new(search, from, through, kind, status, Math.Clamp(p, 1, 10000), oldest, workspace);
        if (from > through) ModelState.AddModelError(nameof(through), text["Billing.DateInvalid"]);
        return await LoadAsync(section, id, service, token) ? Page() : Forbid();
    }

    public async Task<IActionResult> OnPostVerifyAsync([FromRoute] string? section, long? id, BillingService? service, string? password,
        string? code, CancellationToken token)
    {
        if (!await LoadAsync(section, id, service, token)) return Forbid();
        ModelState.CheckProof("verify", password, code, true, text);
        if (!ModelState.IsValid) return Page();
        var result = await access.ReauthenticateFinanceAsync(password ?? "", code ?? "", token);
        if (result == PlatformAccessResult.Forbidden) return Forbid();
        if (result == PlatformAccessResult.Success) return RedirectToPage(new { section = Section, id, service, culture = Culture });
        ModelState.AddModelError("", text[$"Platform.Result.{result}"]);
        return Page();
    }

    public async Task<IActionResult> OnPostDecideAsync(long id, bool approve, string? reason, CancellationToken token)
    {
        if (!await access.AllowsAsync(PlatformAccess.ApprovePayments, token)) return Forbid();
        return await CompleteAsync("purchases", id, null, ModelState.IsValid ? await finance.DecideAsync(id, approve, reason, token) : new("Billing.Invalid"), "", token);
    }

    public async Task<IActionResult> OnPostAdjustAsync(long workspace, CreditKind kind, long credits, string? reason, Guid request, CancellationToken token)
    {
        if (!await access.AllowsAsync(PlatformAccess.AdjustCredits, token)) return Forbid();
        if (request != Guid.Empty) AdjustmentKey = request;
        return await CompleteAsync("adjustments", null, null, ModelState.IsValid ? await finance.AdjustAsync(workspace, kind, credits, reason, request, token) : new("Billing.Invalid"), "", token);
    }

    public async Task<IActionResult> OnPostPackageAsync(long? id, [Bind(Prefix = "Package")] PackageInput package,
        [FromForm(Name = "Package.Price")] string? price, CancellationToken token)
    {
        if (!await access.AllowsAsync(PlatformAccess.WritePackages, token)) return Forbid();
        if (DecimalInput("Package.Price", price, optional: false) is { } amount) package = package with { Price = amount };
        return await CompleteAsync("packages", id, null, ModelState.IsValid ? await finance.SavePackageAsync(id, package, token) : new("Billing.Invalid"), "Package.", token);
    }

    public async Task<IActionResult> OnPostChannelAsync(long? id, [Bind(Prefix = "Channel")] PaymentChannelInput channel, CancellationToken token)
    {
        if (!await access.AllowsAsync(PlatformAccess.WriteChannels, token)) return Forbid();
        return await CompleteAsync("channels", id, null, ModelState.IsValid ? await finance.SaveChannelAsync(id, channel, token) : new("Billing.Invalid"), "Channel.", token);
    }

    public async Task<IActionResult> OnPostRateAsync([FromRoute] string? section, BillingService service, [Bind(Prefix = "Rate")] RateInput rate,
        [FromForm(Name = "Rate.ProviderCost")] string? providerCost, CancellationToken token)
    {
        if (!await access.AllowsAsync(PlatformAccess.WriteRates, token)) return Forbid();
        rate = rate with { ProviderCost = DecimalInput("Rate.ProviderCost", providerCost, optional: true) };
        return await CompleteAsync(section == "trial" ? "trial" : "pricing", null, service,
            ModelState.IsValid ? await finance.SaveRateAsync(service, rate, token) : new("Billing.Invalid"), "Rate.", token);
    }

    private decimal? DecimalInput(string field, string? value, bool optional)
    {
        ModelState.ClearValidationState(field);
        if (string.IsNullOrWhiteSpace(value) && optional)
        {
            ModelState.MarkFieldValid(field);
            return null;
        }
        if (value is { Length: > 0 and <= 24 })
        {
            var normalized = value.Trim().Select(character => character switch
            {
                >= '٠' and <= '٩' => (char)('0' + character - '٠'),
                >= '۰' and <= '۹' => (char)('0' + character - '۰'),
                '٫' => '.',
                _ => character
            }).ToArray();
            if (decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                    CultureInfo.InvariantCulture, out var amount))
            {
                ModelState.MarkFieldValid(field);
                return amount;
            }
        }
        ModelState.AddModelError(field, text["Billing.AmountInvalid"]);
        return null;
    }

    public async Task<IActionResult> OnGetReceiptAsync(long id, CancellationToken token)
    {
        var receipt = await finance.ReceiptAsync(id, token);
        return receipt is null ? NotFound() : File(receipt.Content, receipt.MediaType, receipt.Name);
    }

    private async Task<IActionResult> CompleteAsync(string section, long? id, BillingService? service, BillingResult result,
        string prefix, CancellationToken token)
    {
        if (result.Succeeded)
        {
            FinanceNotice = "Billing.Saved";
            return RedirectToPage(new { section, id = result.Id ?? id, service, culture = Culture });
        }
        ModelState.AddModelError(result.Field is null ? "" : prefix + result.Field, text[result.Error!]);
        return await LoadAsync(section, id, service, token) ? Page() : Forbid();
    }

    private async Task<bool> LoadAsync(string? section, long? id, BillingService? service, CancellationToken token)
    {
        var navigation = new List<string>();
        if (await access.AllowsAsync(PlatformAccess.ReadCredits, token)) navigation.AddRange(["wallets", "ledger"]);
        var mayApprove = await access.AllowsAsync(PlatformAccess.ApprovePayments, token);
        MayReadEvidence = await access.AllowsAsync(PlatformAccess.ReadEvidence, token);
        if (mayApprove || MayReadEvidence) navigation.Add("purchases");
        if (await access.AllowsAsync(PlatformAccess.AdjustCredits, token)) navigation.Add("adjustments");
        var mayPackage = await access.AllowsAsync(PlatformAccess.WritePackages, token);
        if (mayPackage || await access.AllowsAsync(PlatformAccess.ReadPackages, token)) navigation.Add("packages");
        var mayRate = await access.AllowsAsync(PlatformAccess.WriteRates, token);
        if (mayRate || await access.AllowsAsync(PlatformAccess.ReadRates, token)) navigation.AddRange(["pricing", "history", "trial"]);
        if (await access.AllowsAsync(PlatformAccess.WriteChannels, token)) navigation.Add("channels");
        Section = section ?? navigation.FirstOrDefault() ?? "";
        if (!navigation.Contains(Section)) return false;
        Navigation = navigation;
        Verified = await access.IsRecentlyVerifiedAsync(token);
        Edit = id;
        Service = Section == "history" ? service ?? BillingService.BackgroundRemoval : service;
        switch (Section)
        {
            case "wallets": Wallets = await finance.WalletsAsync(Query, token); break;
            case "ledger": Ledger = await finance.HistoryAsync(Query, token); break;
            case "purchases":
                MayWrite = mayApprove;
                Purchases = await finance.PurchasesAsync(Query, token);
                if (id.HasValue && Verified) Purchase = await finance.PurchaseAsync(id.Value, token);
                break;
            case "adjustments": MayWrite = true; break;
            case "packages": MayWrite = mayPackage; Packages = await finance.PackagesAsync(token) ?? []; break;
            case "channels": MayWrite = true; Channels = await finance.ChannelsAsync(token) ?? []; break;
            default: MayWrite = mayRate; RatePage = await finance.RatesAsync(Section == "history" ? Service : null, Query.Page, token); break;
        }
        return true;
    }
}
