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
    IPasswordHasher<RawnaqUser> passwords, TimeProvider clock, TwoFactorProofs proofs,
    IdentityAttemptThrottle throttle) : IAccountAccess
{
    internal const string ChallengeScheme = "Rawnaq.PendingMfa";
    internal const string StampClaim = "rawnaq:challenge-stamp";
    internal const string ModeClaim = "rawnaq:challenge-mode";
    internal const string PortalClaim = "rawnaq:challenge-portal";
    internal const string ChallengeIdClaim = "rawnaq:challenge-id";
    private const string RememberKey = "rawnaq:remember";
    private static readonly RawnaqUser DummyUser = new();
    private static readonly string DummyHash = new PasswordHasher<RawnaqUser>()
        .HashPassword(DummyUser, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));

    private HttpContext Context => accessor.HttpContext!;

    public async Task<LoginOutcome> SignInAsync(LoginPortal portal, string email, string password, bool remember,
        CancellationToken cancellationToken)
    {
        await EndPresentedChallengeAsync(cancellationToken);
        if (IdentityAttemptThrottle.HasControlCharacters(email) || IdentityAttemptThrottle.HasControlCharacters(password))
        {
            _ = passwords.VerifyHashedPassword(DummyUser, DummyHash, password);
            return LoginOutcome.Rejected;
        }
        var normalized = users.NormalizeEmail(email.Trim());
        var ip = Context.Connection.RemoteIpAddress;
        var source = (ip?.IsIPv4MappedToIPv6 == true ? ip.MapToIPv4() : ip)?.ToString() ?? "unknown";
        var failureKey = $"login-password-source:{normalized}:{source}";
        var failureWindow = TimeSpan.FromMinutes(15);
        if (string.IsNullOrEmpty(normalized) ||
            !await throttle.AllowAsync($"login-email:{normalized}", 15, TimeSpan.FromMinutes(1), cancellationToken) ||
            await throttle.IsLimitedAsync(failureKey, 5, failureWindow, cancellationToken))
        {
            _ = passwords.VerifyHashedPassword(DummyUser, DummyHash, password);
            return LoginOutcome.Rejected;
        }
        var user = await database.Users
            .SingleOrDefaultAsync(value => value.NormalizedEmail == normalized, cancellationToken);
        if (!Eligible(user, portal) || await users.IsLockedOutAsync(user!))
        {
            _ = passwords.VerifyHashedPassword(DummyUser, DummyHash, password);
            return LoginOutcome.Rejected;
        }

        var result = await signIn.CheckPasswordSignInAsync(user!, password, lockoutOnFailure: false);
        if (!result.Succeeded)
        {
            await throttle.RecordFailureAsync(failureKey, failureWindow, cancellationToken);
            return LoginOutcome.Rejected;
        }

        var persistent = portal == LoginPortal.Merchant && remember;
        if (portal == LoginPortal.Staff && !user!.TwoFactorEnabled)
        {
            if (!await database.StaffAuthenticatorEnrollments.AnyAsync(row => row.UserId == user.Id &&
                row.ExpiresAtUtc > clock.GetUtcNow().UtcDateTime, cancellationToken))
                return LoginOutcome.Rejected;
            await IssueChallengeAsync(Context, users, user, portal, "enroll", false, clock.GetUtcNow());
            return LoginOutcome.StaffEnrollment;
        }
        if (user!.TwoFactorEnabled)
        {
            if (string.IsNullOrWhiteSpace(await users.GetAuthenticatorKeyAsync(user)))
                return LoginOutcome.Rejected;

            await IssueChallengeAsync(Context, users, user, portal, "login", persistent, clock.GetUtcNow());
            return LoginOutcome.Challenge;
        }

        await signIn.SignInAsync(user, persistent);
        return LoginOutcome.SignedIn;
    }

    public async Task<bool> HasChallengeAsync(LoginPortal portal, CancellationToken cancellationToken) =>
        (await ReadChallengeAsync(portal, cancellationToken)).User is not null;

    public async Task<bool> CompleteChallengeAsync(LoginPortal portal, string code, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var (user, remember, challengeId) = await ReadChallengeAsync(portal, cancellationToken);
        if (user is null || challengeId is null)
        {
            await Context.SignOutAsync(ChallengeScheme);
            return false;
        }
        if (!await throttle.AllowAsync($"mfa-challenge-user:{user.Id}", 10, TimeSpan.FromMinutes(5), cancellationToken))
        {
            await throttle.RevokeChallengeAsync(challengeId, cancellationToken);
            await Context.SignOutAsync(ChallengeScheme);
            return false;
        }

        if (!await proofs.ConsumeAuthenticatorAsync(user, code, cancellationToken))
        {
            var failure = await users.AccessFailedAsync(user);
            if (await throttle.RecordChallengeFailureAsync(challengeId, cancellationToken) ||
                !failure.Succeeded || await users.IsLockedOutAsync(user))
            {
                await throttle.RevokeChallengeAsync(challengeId, cancellationToken);
                await Context.SignOutAsync(ChallengeScheme);
            }
            await transaction.CommitAsync(cancellationToken);
            return false;
        }

        if (!(await users.ResetAccessFailedCountAsync(user)).Succeeded)
            return false;

        await throttle.RevokeChallengeAsync(challengeId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await Context.SignOutAsync(ChallengeScheme);
        await signIn.SignInWithClaimsAsync(user, remember, [new Claim("amr", "mfa")]);
        return true;
    }

    public async Task<bool> StartRecoveryAsync(LoginPortal portal, string code, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var (user, _, challengeId) = await ReadChallengeAsync(portal, cancellationToken);
        if (user is null || challengeId is null)
        {
            await Context.SignOutAsync(ChallengeScheme);
            return false;
        }
        if (!await throttle.AllowAsync($"mfa-challenge-user:{user.Id}", 10, TimeSpan.FromMinutes(5), cancellationToken) ||
            await database.IsIdentityDeletionHeldAsync(user.Id, clock.GetUtcNow().UtcDateTime, cancellationToken))
        {
            await throttle.RevokeChallengeAsync(challengeId, cancellationToken);
            await Context.SignOutAsync(ChallengeScheme);
            return false;
        }
        var normalized = code.Replace("-", "", StringComparison.Ordinal).Trim().ToUpperInvariant();
        var consumed = normalized.Length == 32 && normalized.All(Uri.IsHexDigit) &&
            await database.TwoFactorRecoveryCodes.Where(row => row.UserId == user.Id &&
                row.Digest == TwoFactorProofs.Digest(normalized)).ExecuteDeleteAsync(cancellationToken) == 1;
        if (!consumed)
        {
            var failure = await users.AccessFailedAsync(user);
            if (await throttle.RecordChallengeFailureAsync(challengeId, cancellationToken) ||
                !failure.Succeeded || await users.IsLockedOutAsync(user))
            {
                await throttle.RevokeChallengeAsync(challengeId, cancellationToken);
                await Context.SignOutAsync(ChallengeScheme);
            }
            await transaction.CommitAsync(cancellationToken);
            return false;
        }

        if (!(await users.UpdateSecurityStampAsync(user)).Succeeded)
            return false;
        var now = clock.GetUtcNow();
        database.TwoFactorAudit.Add(new TwoFactorAudit { UserId = user.Id, ActorId = user.Id,
            Action = "RecoveryStarted", AtUtc = now.UtcDateTime });
        await database.AccountSessions.Where(row => row.UserId == user.Id && row.RevokedAtUtc == null)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.RevokedAtUtc, now.UtcDateTime), cancellationToken);
        await database.SaveChangesAsync(cancellationToken);
        await throttle.RevokeChallengeAsync(challengeId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await Context.SignOutAsync(IdentityConstants.ApplicationScheme);
        await IssueChallengeAsync(Context, users, user, portal, "rebind", false, now);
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
        await EndPresentedChallengeAsync(cancellationToken);
        await signIn.SignOutAsync();
    }

    private async Task EndPresentedChallengeAsync(CancellationToken cancellationToken)
    {
        var ticket = await Context.AuthenticateAsync(ChallengeScheme);
        if (ticket.Succeeded && ticket.Principal?.FindFirstValue(ChallengeIdClaim) is { } id)
            await throttle.RevokeChallengeAsync(id, cancellationToken);
        await Context.SignOutAsync(ChallengeScheme);
    }

    private async Task<(RawnaqUser? User, bool Remember, string? ChallengeId)> ReadChallengeAsync(LoginPortal portal, CancellationToken cancellationToken)
    {
        var ticket = await Context.AuthenticateAsync(ChallengeScheme);
        if (!ticket.Succeeded || ticket.Principal?.FindFirstValue(ModeClaim) != "login" ||
            ticket.Principal.FindFirstValue(PortalClaim) != portal.ToString() ||
            ticket.Principal.FindFirstValue(ChallengeIdClaim) is not { } challengeId ||
            ticket.Properties?.ExpiresUtc is not { } expires || expires <= clock.GetUtcNow() ||
            !long.TryParse(ticket.Principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
            return default;

        if (database.Database.CurrentTransaction is not null)
            await proofs.LockUserAsync(id, cancellationToken);
        if (await throttle.IsChallengeRevokedAsync(challengeId, cancellationToken))
            return default;
        var user = await database.Users.SingleOrDefaultAsync(value => value.Id == id, cancellationToken);
        if (!Eligible(user, portal) || user is not { TwoFactorEnabled: true } || await users.IsLockedOutAsync(user) ||
            !string.Equals(ticket.Principal!.FindFirstValue(StampClaim), await users.GetSecurityStampAsync(user), StringComparison.Ordinal))
            return default;

        return (user, portal == LoginPortal.Merchant && ticket.Properties!.Items.TryGetValue(RememberKey, out var value) && value == "1", challengeId);
    }

    private static bool Eligible(RawnaqUser? user, LoginPortal portal) =>
        user is { IsActive: true, EmailConfirmed: true } && (portal == LoginPortal.Merchant
            ? user.Kind == UserKind.Merchant : user.Kind == UserKind.Staff);

    internal static async Task IssueChallengeAsync(HttpContext context, UserManager<RawnaqUser> users, RawnaqUser user,
        LoginPortal portal, string mode, bool remember, DateTimeOffset now)
    {
        var identity = new ClaimsIdentity(ChallengeScheme);
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id.ToString(CultureInfo.InvariantCulture)));
        identity.AddClaim(new Claim(StampClaim, await users.GetSecurityStampAsync(user)));
        identity.AddClaim(new Claim(ModeClaim, mode));
        identity.AddClaim(new Claim(PortalClaim, portal.ToString()));
        identity.AddClaim(new Claim(ChallengeIdClaim, Convert.ToHexString(RandomNumberGenerator.GetBytes(16))));
        var properties = new AuthenticationProperties { ExpiresUtc = now + IdentityAttemptThrottle.ChallengeLifetime };
        properties.Items[RememberKey] = remember ? "1" : "0";
        await context.SignInAsync(ChallengeScheme, new ClaimsPrincipal(identity), properties);
    }
}
