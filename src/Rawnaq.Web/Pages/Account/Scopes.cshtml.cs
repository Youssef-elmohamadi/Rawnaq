using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Rawnaq.Application.Accounts;

namespace Rawnaq.Web.Pages.Account;

[Authorize(Policy = IdentityAccess.ActiveMerchantPolicy)]
public sealed class ScopesModel(IMerchantTeam team) : PageModel
{
    public IReadOnlyList<MerchantScope> Scopes { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        Scopes = await team.ScopesAsync(cancellationToken);
    }
}
