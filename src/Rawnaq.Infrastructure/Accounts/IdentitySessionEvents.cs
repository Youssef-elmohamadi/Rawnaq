using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Accounts;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure.Accounts;

internal sealed class IdentitySessionEvents(RawnaqDbContext database, UserManager<RawnaqUser> users, TimeProvider time)
    : CookieAuthenticationEvents
{
    internal const string SecretKey = "rawnaq:session";
    internal const string OriginalDeadline = "rawnaq:original-deadline";
    private const string Mfa = "rawnaq:mfa";
    private static readonly TimeSpan MaximumAge = TimeSpan.FromHours(8);
    private static readonly TimeSpan StaffIdle = TimeSpan.FromMinutes(30);

    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        if (context.Request.Path.StartsWithSegments("/Admin"))
        {
            var request = context.Request;
            var destination = request.PathBase + request.Path + request.QueryString;
            var login = QueryHelpers.AddQueryString(request.PathBase + "/Admin/Login", "returnUrl", destination);
            context.Response.Redirect(QueryHelpers.AddQueryString(login, "culture", CultureInfo.CurrentUICulture.Name));
            return Task.CompletedTask;
        }
        context.RedirectUri = QueryHelpers.AddQueryString(context.RedirectUri, "culture", CultureInfo.CurrentUICulture.Name);
        return base.RedirectToLogin(context);
    }

    public override Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context)
    {
        context.Response.Redirect(QueryHelpers.AddQueryString(context.Request.PathBase + "/AccessDenied",
            "culture", CultureInfo.CurrentUICulture.Name));
        return Task.CompletedTask;
    }

    public override async Task SigningIn(CookieSigningInContext context)
    {
        if (!long.TryParse(users.GetUserId(context.Principal!), out var userId))
            throw new InvalidOperationException("A session requires an Identity user.");

        var now = time.GetUtcNow();
        var expiry = context.Properties.Items.Remove(OriginalDeadline) && context.Properties.ExpiresUtc is { } original
            ? original : now + MaximumAge;
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var agent = context.Request.Headers.UserAgent.ToString();
        database.AccountSessions.Add(new AccountSession
        {
            Id = Guid.NewGuid(), SecretHash = Hash(secret), UserId = userId, CreatedAtUtc = now.UtcDateTime,
            LastActiveAtUtc = now.UtcDateTime, ExpiresAtUtc = expiry.UtcDateTime,
            Device = Category(agent, [("iPad", "Tablet"), ("Tablet", "Tablet"), ("Mobile", "Mobile"),
                ("Android", "Mobile"), ("Windows", "Desktop"), ("Macintosh", "Desktop"), ("Linux", "Desktop")]),
            Browser = Category(agent, [("Edg", "Edge"), ("Firefox", "Firefox"), ("FxiOS", "Firefox"),
                ("Chrome", "Chrome"), ("CriOS", "Chrome"), ("Safari", "Safari")])
        });
        await database.SaveChangesAsync(context.HttpContext.RequestAborted);
        context.Properties.Items[SecretKey] = secret;
        context.Properties.Items[Mfa] = context.Principal?.HasClaim("amr", "mfa") == true ? "1" : "0";
        context.Properties.IssuedUtc = now;
        context.Properties.ExpiresUtc = expiry;
    }

    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        if (context.Principal?.Identity is not ClaimsIdentity identity ||
            !long.TryParse(users.GetUserId(context.Principal), out var userId) ||
            SecretHash(context.Properties) is not { } hash)
        {
            await RejectAsync(context);
            return;
        }

        var principal = context.Principal;
        var cancellation = context.HttpContext.RequestAborted;
        var now = time.GetUtcNow().UtcDateTime;
        var user = await database.Users.AsNoTracking()
            .SingleOrDefaultAsync(value => value.Id == userId, cancellation);
        var stamp = principal.FindFirstValue(users.Options.ClaimsIdentity.SecurityStampClaimType);
        var memberships = user is { Kind: UserKind.Merchant }
            ? await database.ActiveMerchantMemberships(userId).AsNoTracking()
                .OrderBy(membership => membership.AccountId)
                .Select(membership => membership.AccountId)
                .ToListAsync(cancellation) : [];
        var merchant = user is { Kind: UserKind.Merchant };
        var staff = user is { Kind: UserKind.Staff, TwoFactorEnabled: true } &&
            context.Properties.Items.TryGetValue(Mfa, out var mfa) && mfa == "1";
        var session = database.AccountSessions.Where(value => value.UserId == userId && value.SecretHash == hash &&
            value.RevokedAtUtc == null);
        if (user is not { IsActive: true, EmailConfirmed: true } || string.IsNullOrEmpty(stamp) ||
            !string.Equals(stamp, user.SecurityStamp, StringComparison.Ordinal) || (!merchant && !staff))
        {
            await session.ExecuteUpdateAsync(update => update.SetProperty(value => value.RevokedAtUtc, now), cancellation);
            await RejectAsync(context);
            return;
        }

        var idleCutoff = now - StaffIdle;
        var valid = session.Where(value => value.CreatedAtUtc <= now && value.ExpiresAtUtc > now &&
            (!staff || value.LastActiveAtUtc > idleCutoff));
        // Keep activity monotonic and avoid a write when parallel requests arrive at the same instant.
        var changed = await valid.Where(value => value.LastActiveAtUtc < now).ExecuteUpdateAsync(
            update => update.SetProperty(value => value.LastActiveAtUtc, now), cancellation);
        if (changed == 0 && !await valid.AnyAsync(cancellation))
        {
            await RejectAsync(context);
            return;
        }

        var identityHold = await database.IsIdentityDeletionHeldAsync(userId, now, cancellation);
        foreach (var candidate in principal.Identities)
        {
            foreach (var claim in candidate.FindAll(IdentityAccess.TenantClaim)
                .Concat(candidate.FindAll(IdentityAccess.MerchantClaim))
                .Concat(candidate.FindAll(IdentityAccess.ActiveMerchantClaim))
                .Concat(candidate.FindAll(IdentityAccess.IdentityHoldClaim))
                .Concat(candidate.FindAll(IdentityAccess.StaffMfaClaim))
                .Concat(candidate.FindAll(IdentityAccess.LocaleClaim))
                .Concat(candidate.FindAll(IdentityAccess.ThemeClaim)).ToArray())
                candidate.RemoveClaim(claim);
        }

        identity.AddClaim(new Claim(IdentityAccess.LocaleClaim, user.Locale));
        identity.AddClaim(new Claim(IdentityAccess.ThemeClaim, user.Theme));
        if (identityHold)
            identity.AddClaim(new Claim(IdentityAccess.IdentityHoldClaim, "true"));
        if (merchant)
        {
            identity.AddClaim(new Claim(IdentityAccess.MerchantClaim, "true"));
            if (memberships.Count > 0)
            {
                identity.AddClaim(new Claim(IdentityAccess.ActiveMerchantClaim, "true"));
                var supplied = context.Request.RouteValues["tenantId"]?.ToString();
                long? scoped = supplied is null && memberships.Count == 1 ? memberships[0] : null;
                if (long.TryParse(supplied, NumberStyles.None, CultureInfo.InvariantCulture, out var accountId) &&
                    memberships.Contains(accountId))
                    scoped = accountId;
                if (scoped is { } tenant)
                    identity.AddClaim(new Claim(IdentityAccess.TenantClaim, tenant.ToString(CultureInfo.InvariantCulture)));
            }
        }
        else
            identity.AddClaim(new Claim(IdentityAccess.StaffMfaClaim, "true"));
    }

    internal static string? SecretHash(AuthenticationProperties? properties) =>
        properties?.Items.TryGetValue(SecretKey, out var secret) == true && secret is { Length: 64 } ? Hash(secret) : null;

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(value)));

    private static string Category(string agent, (string Marker, string Name)[] categories) =>
        categories.FirstOrDefault(category => agent.Contains(category.Marker, StringComparison.OrdinalIgnoreCase)).Name ?? "Other";

    private static async Task RejectAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
    }
}
