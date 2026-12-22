using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Billing;
using Rawnaq.Domain.Billing;
using Rawnaq.Web.Localization;

namespace Rawnaq.Web.Pages.Account.Billing;

[Authorize(Policy = IdentityAccess.ActiveMerchantPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class WalletModel(IMerchantBilling billing, UiText text) : PageModel
{
    public WalletView Wallet { get; private set; } = null!;
    public BillingPage<CreditEntry>? History { get; private set; }
    public BillingPage<PurchaseView>? Purchases { get; private set; }
    public BillingPage<ConsumptionLine>? Consumption { get; private set; }
    public BillingQuery Query { get; private set; } = new();
    public string Tab { get; private set; } = "ledger";
    public string Culture => CultureInfo.CurrentUICulture.Name;
    [TempData] public string? BillingNotice { get; set; }

    public async Task<IActionResult> OnGetAsync([FromRoute] long tenantId, string? tab, string? search, DateOnly? from,
        DateOnly? through, CreditKind? kind, PurchaseStatus? status, int p, bool oldest, CancellationToken token)
    {
        var wallet = await billing.WalletAsync(tenantId, token);
        if (wallet is null) return NotFound();
        Wallet = wallet;
        Tab = tab is "purchases" or "usage" or "ledger" ? tab : wallet.Access.History ? "ledger" : "purchases";
        if (from > through) ModelState.AddModelError(nameof(through), text["Billing.DateInvalid"]);
        Query = new(search, from, through, kind, status, p, oldest);
        if (wallet.Access.History && Tab == "ledger") History = await billing.HistoryAsync(tenantId, Query, token);
        if (wallet.Access.History && Tab == "usage") Consumption = await billing.ConsumptionAsync(tenantId, Query, token);
        if ((wallet.Access.Purchase || wallet.Access.History) && Tab == "purchases") Purchases = await billing.PurchasesAsync(tenantId, Query, token);
        return Page();
    }

    public async Task<IActionResult> OnPostCancelAsync([FromRoute] long tenantId, long purchase, CancellationToken token)
    {
        var result = await billing.CancelAsync(tenantId, purchase, token);
        if (result.Error is "Billing.Forbidden" or "Billing.Missing") return NotFound();
        if (!result.Succeeded)
        {
            ModelState.AddModelError("", text[result.Error!]);
            return await OnGetAsync(tenantId, "purchases", null, null, null, null, null, 1, false, token);
        }
        BillingNotice = "Billing.PurchaseCancelled";
        return RedirectToPage(new { tenantId, tab = "purchases", culture = Culture });
    }

    public async Task<IActionResult> OnGetReceiptAsync([FromRoute] long tenantId, long purchase, CancellationToken token)
    {
        var receipt = await billing.ReceiptAsync(tenantId, purchase, token);
        return receipt is null ? NotFound() : File(receipt.Content, receipt.MediaType, receipt.Name);
    }
}
