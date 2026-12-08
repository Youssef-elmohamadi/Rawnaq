using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Accounts;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure.Accounts;

internal sealed class AccountAccess(RawnaqDbContext database, UserManager<RawnaqUser> users,
    SignInManager<RawnaqUser> signIn, IHttpContextAccessor accessor,
    IPasswordHasher<RawnaqUser> passwords, TimeProvider clock) : IAccountAccess
{
    internal const string ChallengeScheme = "Rawnaq.PendingMfa";
    private const string StampClaim = "rawnaq:challenge-stamp";
    private const string RememberKey = "rawnaq:remember";
    private static readonly RawnaqUser DummyUser = new();
    private static readonly string DummyHash = new PasswordHasher<RawnaqUser>()
        .HashPassword(DummyUser, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));

    private HttpContext Context => accessor.HttpContext!;

    public async Task<LoginOutcome> SignInAsync(LoginPortal portal, string email, string password, bool remember,
        CancellationToken cancellationToken)
    {
        await Context.SignOutAsync(ChallengeScheme);
        var normalized = users.NormalizeEmail(email.Trim());
        var user = await database.Users
            .SingleOrDefaultAsync(value => value.NormalizedEmail == normalized, cancellationToken);
        if (!await EligibleAsync(user, portal, cancellationToken) || await users.IsLockedOutAsync(user!))
        {
            _ = passwords.VerifyHashedPassword(DummyUser, DummyHash, password);
            return LoginOutcome.Rejected;
        }

        var result = await signIn.CheckPasswordSignInAsync(user!, password, lockoutOnFailure: true);
        if (!result.Succeeded)
            return LoginOutcome.Rejected;

        var persistent = portal == LoginPortal.Merchant && remember;
        if (user!.TwoFactorEnabled)
        {
            if (string.IsNullOrWhiteSpace(await users.GetAuthenticatorKeyAsync(user)))
                return LoginOutcome.Rejected;

            var identity = new ClaimsIdentity(ChallengeScheme);
            identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id.ToString(CultureInfo.InvariantCulture)));
            identity.AddClaim(new Claim(StampClaim, await users.GetSecurityStampAsync(user)));
            var properties = new AuthenticationProperties { ExpiresUtc = clock.GetUtcNow().AddMinutes(5) };
            properties.Items[RememberKey] = persistent ? "1" : "0";
            await Context.SignInAsync(ChallengeScheme, new ClaimsPrincipal(identity), properties);
            return LoginOutcome.Challenge;
        }

        await signIn.SignInAsync(user, persistent);
        return LoginOutcome.SignedIn;
    }

    public async Task<bool> HasChallengeAsync(LoginPortal portal, CancellationToken cancellationToken) =>
        (await ReadChallengeAsync(portal, cancellationToken)).User is not null;

    public async Task<bool> CompleteChallengeAsync(LoginPortal portal, string code, CancellationToken cancellationToken)
    {
        var (user, remember) = await ReadChallengeAsync(portal, cancellationToken);
        if (user is null)
        {
            await Context.SignOutAsync(ChallengeScheme);
            return false;
        }

        if (!await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, code))
        {
            var failure = await users.AccessFailedAsync(user);
            if (!failure.Succeeded || await users.IsLockedOutAsync(user))
                await Context.SignOutAsync(ChallengeScheme);
            return false;
        }

        if (!(await users.ResetAccessFailedCountAsync(user)).Succeeded)
            return false;

        await Context.SignOutAsync(ChallengeScheme);
        await signIn.SignInWithClaimsAsync(user, remember, [new Claim("amr", "mfa")]);
        return true;
    }

    public async Task SignOutAsync(CancellationToken cancellationToken)
    {
        var ticket = await Context.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        if (ticket.Succeeded && ticket.Principal is { } principal && long.TryParse(users.GetUserId(principal), out var userId)
            && IdentitySessionEvents.SecretHash(ticket.Properties) is { } hash)
        {
            var now = clock.GetUtcNow().UtcDateTime;
            await database.AccountSessions.Where(value => value.UserId == userId && value.SecretHash == hash &&
                value.RevokedAtUtc == null).ExecuteUpdateAsync(update => update.SetProperty(value => value.RevokedAtUtc, now),
                    cancellationToken);
        }
        await Context.SignOutAsync(ChallengeScheme);
        await signIn.SignOutAsync();
    }

    private async Task<(RawnaqUser? User, bool Remember)> ReadChallengeAsync(LoginPortal portal, CancellationToken cancellationToken)
    {
        var ticket = await Context.AuthenticateAsync(ChallengeScheme);
        if (!ticket.Succeeded || !long.TryParse(ticket.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
            return default;

        var user = await database.Users.SingleOrDefaultAsync(value => value.Id == id, cancellationToken);
        if (!await EligibleAsync(user, portal, cancellationToken) || user is not { TwoFactorEnabled: true } || await users.IsLockedOutAsync(user) ||
            ticket.Principal!.FindFirstValue(StampClaim) != await users.GetSecurityStampAsync(user))
            return default;

        return (user, portal == LoginPortal.Merchant && ticket.Properties!.Items.TryGetValue(RememberKey, out var value) && value == "1");
    }

    private async Task<bool> EligibleAsync(RawnaqUser? user, LoginPortal portal, CancellationToken cancellationToken) =>
        user is { IsActive: true, EmailConfirmed: true } && (portal == LoginPortal.Merchant
            ? await database.CanEnterMerchantAsync(user, clock.GetUtcNow().UtcDateTime, cancellationToken)
            : user is { Kind: UserKind.Staff, TwoFactorEnabled: true });
}
