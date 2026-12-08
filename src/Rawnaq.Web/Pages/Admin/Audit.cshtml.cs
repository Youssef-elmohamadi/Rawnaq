using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Rawnaq.Application.Accounts;

namespace Rawnaq.Web.Pages.Admin;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AuditModel(IPlatformStaffAccess access) : PageModel
{
    public IReadOnlyList<PlatformAudit> Entries { get; private set; } = [];
    public async Task OnGetAsync(CancellationToken cancellationToken) =>
        Entries = await access.ListAuditAsync(cancellationToken);
}
