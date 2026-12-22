using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Billing;
using Rawnaq.Application.Projects;
using Rawnaq.Domain.Billing;
using Rawnaq.Domain.Stores;
using Rawnaq.Web.Localization;

namespace Rawnaq.Web.Pages.Account.Billing;

[Authorize(Policy = IdentityAccess.ActiveMerchantPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class QuoteModel(IMerchantBilling billing, IProjects projects, UiText text) : PageModel
{
    public WalletView Wallet { get; private set; } = null!;
    public ProjectView Project { get; private set; } = null!;
    public ReviewPage Products { get; private set; } = null!;
    public QuoteView? Quote { get; private set; }
    public IReadOnlyList<BillingService> Missing { get; private set; } = [];
    public string? Problem { get; private set; }
    public string? Search { get; private set; }
    public QuoteRequest Selection { get; private set; } = new([], true, false, 1, true, []);
    public string Culture => CultureInfo.CurrentUICulture.Name;
    public bool CanAccept => Quote is { AcceptedUtc: null } && Problem is null;

    public async Task<IActionResult> OnGetAsync([FromRoute] long tenantId, [FromRoute] long projectId, Guid? quote, string? search, int p,
        CancellationToken token)
    {
        if (!await LoadAsync(tenantId, projectId, search, p, token)) return NotFound();
        var language = Project.Overrides.Language ?? Project.Brand.Language;
        Selection = Selection with { Arabic = language != ContentLanguage.English, English = language is ContentLanguage.English or ContentLanguage.Both };
        if (quote is { } reference)
        {
            var result = await billing.ReadQuoteAsync(tenantId, projectId, reference, token);
            if (result.Error is "Billing.Forbidden" or "Billing.Missing") return NotFound();
            Quote = result.Quote;
            Problem = result.Error;
            if (Quote is not null) Selection = Quote.Selection;
        }
        return Page();
    }

    public async Task<IActionResult> OnPostEstimateAsync([FromRoute] long tenantId, [FromRoute] long projectId, long[]? selected,
        BillingService[]? services, bool arabic, bool english, int variations, bool useTrial, string? search, int p, CancellationToken token)
    {
        if (!await LoadAsync(tenantId, projectId, search, p, token)) return NotFound();
        Selection = new(selected ?? [], arabic, english, variations, useTrial, services ?? []);
        if (!ModelState.IsValid) return Page();
        var result = await billing.EstimateAsync(tenantId, projectId, Selection, token);
        if (result.Error == "Billing.Forbidden") return NotFound();
        if (result.Error is not null)
        {
            Missing = result.Missing ?? [];
            ModelState.AddModelError("", text[result.Error]);
            return Page();
        }
        return RedirectToPage(new { tenantId, projectId, quote = result.Quote!.Reference, search, p = Products.Page, culture = Culture });
    }

    public async Task<IActionResult> OnPostAcceptAsync([FromRoute] long tenantId, [FromRoute] long projectId,
        Guid quote, CancellationToken token)
    {
        if (ModelState.IsValid)
        {
            var result = await billing.AcceptAsync(tenantId, projectId, quote, token);
            if (result.Error is "Billing.Forbidden" or "Billing.Missing") return NotFound();
            if (result.Succeeded) return RedirectToPage(new { tenantId, projectId, quote, culture = Culture });
            ModelState.AddModelError("", text[result.Error!]);
        }
        return await OnGetAsync(tenantId, projectId, quote, null, 1, token);
    }

    private async Task<bool> LoadAsync(long workspace, long project, string? search, int page, CancellationToken token)
    {
        if (await billing.WalletAsync(workspace, token) is not { Access.Consume: true } wallet ||
            await projects.ReadAsync(workspace, project, token) is not { } record ||
            await projects.ReviewAsync(workspace, project, search, CatalogFilter.All, page, token) is not { } products)
            return false;
        Wallet = wallet;
        Project = record;
        Products = products;
        Search = search;
        return true;
    }
}
