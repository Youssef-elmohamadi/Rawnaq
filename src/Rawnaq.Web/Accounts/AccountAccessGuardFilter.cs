using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Rawnaq.Application.Accounts;

namespace Rawnaq.Web.Accounts;

internal sealed class AccountAccessGuardFilter : IAsyncPageFilter
{
    public Task OnPageHandlerSelectionAsync(PageHandlerSelectedContext context) => Task.CompletedTask;

    public async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        var user = context.HttpContext.User;
        if (user.Identity?.IsAuthenticated == true)
        {
            var path = context.ActionDescriptor.ViewEnginePath;
            var method = context.HttpContext.Request.Method;
            if (HttpMethods.IsGet(method) && path is ("/Account/Login" or "/Admin/Login" or "/Account/Register"))
            {
                context.Result = new RedirectToPageResult("/Account/Home", new
                {
                    culture = CultureInfo.CurrentUICulture.Name,
                    returnUrl = context.HttpContext.Request.Query["returnUrl"].ToString()
                });
                return;
            }
            if (user.HasClaim(IdentityAccess.IdentityHoldClaim, "true") && !AllowedDuringDeletionHold(path, method))
            {
                context.Result = path is ("/Account/Sessions" or "/Account/Home") && HttpMethods.IsGet(method)
                    ? new RedirectToPageResult("/Account/Settings", new { culture = CultureInfo.CurrentUICulture.Name })
                    : new ForbidResult();
                return;
            }
            if (user.HasClaim(IdentityAccess.MerchantClaim, "true") &&
                !user.HasClaim(IdentityAccess.ActiveMerchantClaim, "true") &&
                !AllowedWithoutActiveMembership(path))
            {
                context.Result = new ForbidResult();
                return;
            }
        }
        await next();
    }

    private static bool AllowedDuringDeletionHold(string path, string method) =>
        ((path is "/Account/Settings" or "/Index") && HttpMethods.IsGet(method)) ||
        path is "/Account/Logout" or "/AccessDenied" or "/Error";

    private static bool AllowedWithoutActiveMembership(string path) =>
        path is "/Account/Home" or "/Account/Settings" or "/Account/ConfirmEmailChange" or "/Account/AcceptTeamInvitation"
            or "/Account/Password" or "/Account/TwoFactor" or "/Account/Sessions" or "/Account/Logout"
            or "/AccessDenied" or "/Error" or "/Preferences" or "/Index";
}
