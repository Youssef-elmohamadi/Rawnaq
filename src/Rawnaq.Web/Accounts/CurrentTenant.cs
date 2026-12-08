using System.Globalization;
using Microsoft.AspNetCore.Identity;
using Rawnaq.Application.Accounts;

namespace Rawnaq.Web.Accounts;

internal sealed class CurrentTenant(IHttpContextAccessor accessor) : ICurrentTenant
{
    public long? AccountId
    {
        get
        {
            var identity = accessor.HttpContext?.User.Identities.FirstOrDefault(
                candidate => candidate.IsAuthenticated && candidate.AuthenticationType == IdentityConstants.ApplicationScheme);
            var value = identity?.FindFirst(IdentityAccess.TenantClaim)?.Value;
            return long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var accountId) && accountId > 0
                ? accountId : null;
        }
    }
}
