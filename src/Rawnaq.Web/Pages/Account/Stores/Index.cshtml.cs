using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Stores;
using Rawnaq.Domain.Stores;

namespace Rawnaq.Web.Pages.Account.Stores;

[Authorize(Policy = IdentityAccess.ActiveMerchantPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class IndexModel(IStores stores) : PageModel
{
    public long Workspace { get; private set; }
    public StoreList Listing { get; private set; } = null!;
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }
    [BindProperty(SupportsGet = true)] public StorePlatform? Platform { get; set; }
    [BindProperty(SupportsGet = true)] public StoreStatus Status { get; set; }
    [BindProperty(SupportsGet = true)] public StoreSort Sort { get; set; }
    [BindProperty(SupportsGet = true, Name = "p")] public int PageNumber { get; set; } = 1;

    public async Task<IActionResult> OnGetAsync([FromRoute] long tenantId, CancellationToken cancellationToken)
    {
        Workspace = tenantId;
        if (Search?.Length > 160) Search = Search[..160];
        if (Platform.HasValue && !Enum.IsDefined(Platform.Value)) Platform = null;
        if (!Enum.IsDefined(Status)) Status = StoreStatus.Active;
        if (!Enum.IsDefined(Sort)) Sort = StoreSort.Updated;
        var result = await stores.ListAsync(tenantId, new(Search?.Trim(), Platform, Status, Sort, PageNumber), cancellationToken);
        if (result is null) return NotFound();
        Listing = result;
        return Page();
    }
}
