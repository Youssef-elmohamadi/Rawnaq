using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Rawnaq.Application.Accounts;
using Rawnaq.Web.Localization;
using Rawnaq.Web.Presentation;

namespace Rawnaq.Web.Pages.Admin;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AuditModel(IPlatformStaffAccess access, UiText text) : PageModel
{
    public IReadOnlyList<AuditRow> Entries { get; private set; } = [];
    public async Task OnGetAsync(CancellationToken cancellationToken) =>
        Entries = (await access.ListAuditAsync(cancellationToken)).Select(entry => AuditRow.From(entry, text)).ToArray();
}
