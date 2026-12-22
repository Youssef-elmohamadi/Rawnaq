using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;
using Rawnaq.Application.Accounts;

namespace Rawnaq.Web.Pages.Account;

[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class HomeModel(IAuthorizationService authorization, IMerchantTeam teams, IAccountSettings settings) : PageModel
{
    public async Task<IActionResult> OnGetAsync(string? returnUrl, CancellationToken cancellationToken)
    {
        var staff = User.HasClaim(IdentityAccess.StaffMfaClaim, "true");
        var merchant = User.HasClaim(IdentityAccess.MerchantClaim, "true");
        var active = merchant && User.HasClaim(IdentityAccess.ActiveMerchantClaim, "true");
        if (returnUrl is { Length: > 0 and <= 2048 } && Url.IsLocalUrl(returnUrl))
        {
            var local = Url.Content(returnUrl)!;
            var parts = local.Split('?', 2);
            var path = new PathString(parts[0]);
            var query = QueryHelpers.ParseQuery(parts.Length == 2 ? parts[1] : "");
            if (path.StartsWithSegments(Request.PathBase, out var relative) &&
                !query.ContainsKey("handler") &&
                await CanReturnAsync(relative.Value ?? "", staff, merchant, active, cancellationToken))
            {
                query.Remove("ui-culture");
                query["culture"] = CultureInfo.CurrentUICulture.Name;
                return LocalRedirect(parts[0] + QueryString.Create(query));
            }
        }

        if (merchant && active && !staff && await teams.ScopesAsync(cancellationToken) is { Count: 1 } single)
            return RedirectToPage(single[0].CanOpenTeam ? "/Account/Team" : "/Account/TenantSettings",
                new { tenantId = single[0].AccountId, culture = CultureInfo.CurrentUICulture.Name });

        var page = active ? "/Account/Scopes" : "/Account/Settings";
        if (staff)
        {
            foreach (var (permission, target) in StaffDestinations)
                if ((await authorization.AuthorizeAsync(User, permission)).Succeeded)
                {
                    page = target;
                    break;
                }
        }
        return RedirectToPage(page, new { culture = CultureInfo.CurrentUICulture.Name });
    }

    private static readonly (string Permission, string Page)[] StaffDestinations =
        [(PlatformAccess.Home, "/Admin/Index"), (PlatformAccess.ManageStaff, "/Admin/Staff"), (PlatformAccess.ReadAudit, "/Admin/Audit")];

    private async Task<bool> CanReturnAsync(string path, bool staff, bool merchant, bool active, CancellationToken token)
    {
        var target = path.TrimEnd('/').ToLowerInvariant();
        if (target is "/account/settings" or "/account/sessions" or "/account/password/change" or "/account/twofactor" or "/account/confirmemailchange")
            return true;
        if (target == "/account/acceptteaminvitation")
            return merchant;
        if (target == "/account/scopes")
            return active;
        if (staff)
        {
            foreach (var (permission, page) in StaffDestinations)
                if (string.Equals(page, target, StringComparison.OrdinalIgnoreCase) || target == "/admin" && permission == PlatformAccess.Home)
                    return (await authorization.AuthorizeAsync(User, permission)).Succeeded;
        }
        var segments = target.Split('/');
        if (active && segments.Length is >= 4 and <= 6 && segments[1] == "account" && segments[2] == "stores" &&
            long.TryParse(segments[3], NumberStyles.None, CultureInfo.InvariantCulture, out var workspace))
            return await teams.AllowsAsync(workspace, MerchantPermission.View, token);
        if (!active || segments.Length != 4 || segments[1] != "account" ||
            !long.TryParse(segments[3], NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            return false;
        return segments[2] switch
        {
            "team" => await teams.AllowsAsync(id, MerchantPermission.ViewTeam, token),
            "tenantsettings" => await settings.ReadTenantAsync(id, token) is not null,
            _ => false
        };
    }
}
