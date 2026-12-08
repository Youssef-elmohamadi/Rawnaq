using Microsoft.AspNetCore.Authorization;
using Rawnaq.Application.Accounts;

namespace Rawnaq.Web.Accounts;

internal sealed record PlatformPermissionRequirement(string Code) : IAuthorizationRequirement;

internal sealed class PlatformPermissionHandler(IPlatformStaffAccess access, IHttpContextAccessor context)
    : AuthorizationHandler<PlatformPermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext authorization,
        PlatformPermissionRequirement requirement)
    {
        if (authorization.User.HasClaim(IdentityAccess.StaffMfaClaim, "true") &&
            await access.AllowsAsync(requirement.Code, context.HttpContext?.RequestAborted ?? default))
            authorization.Succeed(requirement);
    }
}
