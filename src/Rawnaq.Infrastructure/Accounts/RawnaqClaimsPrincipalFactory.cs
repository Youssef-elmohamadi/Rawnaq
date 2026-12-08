using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Rawnaq.Infrastructure.Accounts;

internal sealed class RawnaqClaimsPrincipalFactory(
    UserManager<RawnaqUser> users, RoleManager<IdentityRole<long>> roles, IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<RawnaqUser, IdentityRole<long>>(users, roles, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(RawnaqUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        foreach (var claim in identity.FindAll("amr").Concat(identity.FindAll(identity.RoleClaimType)).ToArray())
            identity.RemoveClaim(claim);

        return identity;
    }
}
