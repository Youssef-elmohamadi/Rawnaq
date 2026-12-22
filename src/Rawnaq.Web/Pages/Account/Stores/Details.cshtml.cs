using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Stores;

namespace Rawnaq.Web.Pages.Account.Stores;

[Authorize(Policy = IdentityAccess.ActiveMerchantPolicy)]
[EnableRateLimiting("MerchantTeamAttempts")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class DetailsModel(IStores stores) : PageModel
{
    public long Workspace { get; private set; }
    public StoreView View { get; private set; } = null!;
    [TempData] public string? StoreNotice { get; set; }

    public async Task<IActionResult> OnGetAsync([FromRoute] long tenantId, [FromRoute] long storeId, CancellationToken cancellationToken)
    {
        var result = await stores.ReadAsync(tenantId, storeId, cancellationToken);
        if (result is null) return NotFound();
        Workspace = tenantId;
        View = result;
        return Page();
    }

    public async Task<IActionResult> OnGetLogoAsync([FromRoute] long tenantId, [FromRoute] long storeId, CancellationToken cancellationToken)
    {
        var logo = await stores.OpenLogoAsync(tenantId, storeId, cancellationToken);
        return logo is null ? NotFound() : File(logo, "image/webp");
    }

    public async Task<IActionResult> OnPostArchiveAsync([FromRoute] long tenantId, [FromRoute] long storeId, Guid version,
        bool? archive, CancellationToken cancellationToken)
    {
        if (archive is null || !ModelState.IsValid) return BadRequest();
        var result = await stores.ArchiveAsync(tenantId, storeId, version, archive.Value, cancellationToken);
        if (result.Outcome == StoreOutcome.Forbidden) return Forbid();
        if (result.Outcome == StoreOutcome.Missing) return NotFound();
        StoreNotice = result.Outcome == StoreOutcome.Conflict ? "Store.Conflict" : archive.Value ? "Store.ArchivedDone" : "Store.Restored";
        return RedirectToPage(new { tenantId, storeId, culture = CultureInfo.CurrentUICulture.Name });
    }
}
