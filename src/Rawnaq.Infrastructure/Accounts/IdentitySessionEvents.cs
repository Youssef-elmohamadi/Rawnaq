using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Accounts;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure.Accounts;

internal sealed class IdentitySessionEvents(RawnaqDbContext database, UserManager<RawnaqUser> users, TimeProvider time)
    : CookieAuthenticationEvents
{
    private const string Started = "rawnaq:started";
    private const string Active = "rawnaq:active";
    private const string Mfa = "rawnaq:mfa";
    private static readonly TimeSpan MaximumAge = TimeSpan.FromHours(8);
    private static readonly TimeSpan StaffIdle = TimeSpan.FromMinutes(30);

    public override Task SigningIn(CookieSigningInContext context)
    {
        var now = time.GetUtcNow();
        WriteTime(context.Properties, Started, now);
        WriteTime(context.Properties, Active, now);
        context.Properties.ExpiresUtc = now + MaximumAge;
        context.Properties.Items[Mfa] = context.Principal?.HasClaim("amr", "mfa") == true ? "1" : "0";
        return Task.CompletedTask;
    }

    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal;
        var now = time.GetUtcNow();
        var started = ReadTime(context.Properties, Started);
        var active = ReadTime(context.Properties, Active);

        if (principal?.Identity is not ClaimsIdentity identity || started is null || active is null ||
            now < started || now < active || now - started >= MaximumAge ||
            !long.TryParse(users.GetUserId(principal), out var userId))
        {
            await RejectAsync(context);
            return;
        }

        var user = await database.Users.AsNoTracking().Include(value => value.Account)
            .SingleOrDefaultAsync(value => value.Id == userId, context.HttpContext.RequestAborted);
        var stamp = principal.FindFirstValue(users.Options.ClaimsIdentity.SecurityStampClaimType);
        if (user is null || !user.IsActive || !user.EmailConfirmed || string.IsNullOrEmpty(stamp) ||
            !string.Equals(stamp, user.SecurityStamp, StringComparison.Ordinal))
        {
            await RejectAsync(context);
            return;
        }

        foreach (var candidate in principal.Identities)
        {
            foreach (var claim in candidate.FindAll(IdentityAccess.TenantClaim)
                .Concat(candidate.FindAll(IdentityAccess.StaffMfaClaim)).ToArray())
                candidate.RemoveClaim(claim);
        }

        if (user.Kind == UserKind.Merchant && user.Account is { IsActive: true } account)
        {
            identity.AddClaim(new Claim(IdentityAccess.TenantClaim, account.Id.ToString(CultureInfo.InvariantCulture)));
            return;
        }

        if (user.Kind != UserKind.Staff || user.AccountId is not null || !user.TwoFactorEnabled ||
            !context.Properties.Items.TryGetValue(Mfa, out var mfa) || mfa != "1" || now - active >= StaffIdle)
        {
            await RejectAsync(context);
            return;
        }

        identity.AddClaim(new Claim(IdentityAccess.StaffMfaClaim, "true"));
        WriteTime(context.Properties, Active, now);
        context.Properties.IssuedUtc = now;
        context.Properties.ExpiresUtc = now + StaffIdle < started.Value + MaximumAge
            ? now + StaffIdle : started.Value + MaximumAge;
        context.ShouldRenew = true;
    }

    private static async Task RejectAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
    }

    private static void WriteTime(AuthenticationProperties properties, string key, DateTimeOffset value) =>
        properties.Items[key] = value.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset? ReadTime(AuthenticationProperties properties, string key) =>
        properties.Items.TryGetValue(key, out var value) &&
        DateTimeOffset.TryParseExact(value, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time : null;
}
