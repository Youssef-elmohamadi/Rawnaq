using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Accounts;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure.Accounts;

internal sealed class TwoFactorAccess(RawnaqDbContext database, UserManager<RawnaqUser> users,
    ProtectedIdentityStore store, IHttpContextAccessor accessor, IDataProtectionProvider protection,
    TwoFactorProofs proofs, TimeProvider time, SensitiveVerificationGate gate, IdentityAttemptThrottle throttle) : ITwoFactor
{
    private const string SetupCookie = "__Host-Rawnaq.FactorSetup";
    private static readonly TimeSpan SetupLifetime = TimeSpan.FromMinutes(5);
    private ITimeLimitedDataProtector Protector => protection.CreateProtector("Rawnaq.Identity.FactorSetup.v1").ToTimeLimitedDataProtector();
    private HttpContext Context => accessor.HttpContext!;
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<TwoFactorStatus?> StatusAsync(CancellationToken cancellationToken)
    {
        var actor = await ReadActorAsync(cancellationToken);
        return actor is null ? null : new TwoFactorStatus(actor.User.TwoFactorEnabled, actor.User.Kind == UserKind.Staff,
            actor.Mode != "manage", actor.Mode == "enroll", actor.Mode != "manage" ? 0 :
                await database.TwoFactorRecoveryCodes.CountAsync(row => row.UserId == actor.User.Id, cancellationToken));
    }

    public async Task<bool> StartAsync(string password, string enrollmentCode, CancellationToken cancellationToken)
    {
        var actor = await ReadActorAsync(cancellationToken);
        if (actor is null || await database.IsIdentityDeletionHeldAsync(actor.User.Id, Now, cancellationToken))
            return false;
        string? enrollmentDigest = null;
        if (actor.Mode == "manage")
        {
            await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
            actor = await ReadActorAsync(cancellationToken);
            if (actor is null || actor.User.TwoFactorEnabled || actor.User.Kind != UserKind.Merchant)
                return false;
            var verification = await gate.VerifyAuthenticatedAsync(actor.User, password, null,
                requireMfaWhenEnabled: false, checkPassword: true, cancellationToken);
            if (verification != VerificationStatus.Succeeded)
            {
                await transaction.CommitAsync(cancellationToken);
                if (verification == VerificationStatus.SessionRevoked)
                    await gate.SignOutApplicationAsync();
                return false;
            }
            await transaction.CommitAsync(cancellationToken);
        }
        else if (actor.Mode == "enroll")
        {
            if (!await throttle.AllowAsync($"mfa-challenge-user:{actor.User.Id}", 10, TimeSpan.FromMinutes(5), cancellationToken))
            {
                await throttle.RevokeChallengeAsync(actor.Binding, cancellationToken);
                await ClearCookiesAsync();
                return false;
            }
            if (enrollmentCode.Length != 32 || !enrollmentCode.All(Uri.IsHexDigit) ||
                !await ValidEnrollmentAsync(actor.User.Id, enrollmentDigest = TwoFactorProofs.Digest(enrollmentCode.ToUpperInvariant()), cancellationToken))
            {
                if (await throttle.RecordChallengeFailureAsync(actor.Binding, cancellationToken))
                    await ClearCookiesAsync();
                return false;
            }
        }
        var state = new SetupState(actor.User.Id, actor.Binding, actor.Stamp, actor.Mode,
            users.GenerateNewAuthenticatorKey(), enrollmentDigest);
        Context.Response.Cookies.Append(SetupCookie, Protector.Protect(JsonSerializer.Serialize(state), SetupLifetime),
            SetupCookieOptions());
        return true;
    }

    public async Task<TwoFactorSetup?> SetupAsync(CancellationToken cancellationToken)
    {
        var actor = await ReadActorAsync(cancellationToken);
        var setup = ReadSetup(actor);
        return actor is null || setup is null ? null : new TwoFactorSetup(setup.Key, actor.User.Email!);
    }

    public async Task<IReadOnlyList<string>?> FinishAsync(string code, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var actor = await ReadActorAsync(cancellationToken);
        var setup = ReadSetup(actor);
        if (actor is null || setup is null || (actor.Mode == "manage" && actor.User.TwoFactorEnabled) ||
            await database.IsIdentityDeletionHeldAsync(actor.User.Id, Now, cancellationToken))
            return null;

        if (actor.Mode != "manage" && !await throttle.AllowAsync($"mfa-challenge-user:{actor.User.Id}", 10, TimeSpan.FromMinutes(5), cancellationToken))
        {
            await throttle.RevokeChallengeAsync(actor.Binding, cancellationToken);
            await ClearCookiesAsync();
            return null;
        }

        if (actor.Mode == "enroll")
        {
            var removed = await database.StaffAuthenticatorEnrollments.Where(row => row.UserId == actor.User.Id &&
                row.Digest == setup.EnrollmentDigest && row.ExpiresAtUtc > Now).ExecuteDeleteAsync(cancellationToken);
            if (removed != 1)
                return null;
        }

        await store.SetAuthenticatorKeyAsync(actor.User, setup.Key, cancellationToken);
        if (!(await users.UpdateAsync(actor.User)).Succeeded ||
            !await proofs.ConsumeAuthenticatorAsync(actor.User, code, cancellationToken) ||
            !(await users.SetTwoFactorEnabledAsync(actor.User, true)).Succeeded)
        {
            await transaction.RollbackAsync(cancellationToken);
            database.ChangeTracker.Clear();
            if (actor.Mode == "manage")
                await gate.RecordAuthenticatedFailureAfterRollbackAsync(actor.User.Id, cancellationToken);
            else if (await throttle.RecordChallengeFailureAsync(actor.Binding, cancellationToken))
                await ClearCookiesAsync();
            return null;
        }

        var codes = await ReplaceCodesAsync(actor.User.Id, cancellationToken);
        if (!await RevokeAsync(actor.User, actor.Mode == "rebind" ? "Rebound" : "Enabled", cancellationToken))
            return null;
        if (actor.Mode != "manage")
            await throttle.RevokeChallengeAsync(actor.Binding, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await ClearCookiesAsync();
        return codes;
    }

    public async Task<IReadOnlyList<string>?> RegenerateAsync(string password, string code, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var actor = await ReadActorAsync(cancellationToken);
        if (actor is not { Mode: "manage", User.TwoFactorEnabled: true } ||
            await database.IsIdentityDeletionHeldAsync(actor.User.Id, Now, cancellationToken))
            return null;
        var verification = await gate.VerifyAuthenticatedAsync(actor.User, password, code,
            requireMfaWhenEnabled: true, checkPassword: true, cancellationToken);
        if (verification != VerificationStatus.Succeeded)
        {
            await transaction.CommitAsync(cancellationToken);
            if (verification == VerificationStatus.SessionRevoked)
                await gate.SignOutApplicationAsync();
            return null;
        }

        var codes = await ReplaceCodesAsync(actor.User.Id, cancellationToken);
        Audit(actor.User.Id, "RecoveryCodesRegenerated");
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return codes;
    }

    public async Task<bool> DisableAsync(string password, string code, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var actor = await ReadActorAsync(cancellationToken);
        if (actor is not { Mode: "manage", User: { Kind: UserKind.Merchant, TwoFactorEnabled: true } } ||
            await database.IsIdentityDeletionHeldAsync(actor.User.Id, Now, cancellationToken))
            return false;
        var verification = await gate.VerifyAuthenticatedAsync(actor.User, password, code,
            requireMfaWhenEnabled: true, checkPassword: true, cancellationToken);
        if (verification != VerificationStatus.Succeeded)
        {
            await transaction.CommitAsync(cancellationToken);
            if (verification == VerificationStatus.SessionRevoked)
                await gate.SignOutApplicationAsync();
            return false;
        }

        if (!(await users.SetTwoFactorEnabledAsync(actor.User, false)).Succeeded ||
            !(await users.RemoveAuthenticationTokenAsync(actor.User, "[AspNetUserStore]", "AuthenticatorKey")).Succeeded)
            return false;
        await database.TwoFactorRecoveryCodes.Where(row => row.UserId == actor.User.Id).ExecuteDeleteAsync(cancellationToken);
        if (!await RevokeAsync(actor.User, "Disabled", cancellationToken))
            return false;
        await transaction.CommitAsync(cancellationToken);
        await ClearCookiesAsync();
        return true;
    }

    private async Task<Actor?> ReadActorAsync(CancellationToken cancellationToken)
    {
        var ticket = await Context.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        var managed = ticket.Succeeded;
        if (!managed)
            ticket = await Context.AuthenticateAsync(AccountAccess.ChallengeScheme);
        var principal = ticket.Principal;
        var mode = managed ? "manage" : principal?.FindFirstValue(AccountAccess.ModeClaim);
        if (!ticket.Succeeded || principal is null || mode is not ("manage" or "enroll" or "rebind") ||
            !long.TryParse(users.GetUserId(principal), out var id))
            return null;

        var inTransaction = database.Database.CurrentTransaction is not null;
        if (inTransaction)
            await proofs.LockUserAsync(id, cancellationToken);
        var identities = inTransaction ? database.Users.AsTracking() : database.Users.AsNoTracking();
        var user = await identities.SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        var stamp = principal.FindFirstValue(managed ? users.Options.ClaimsIdentity.SecurityStampClaimType : AccountAccess.StampClaim);
        if (user is not { IsActive: true, EmailConfirmed: true } || stamp is null ||
            !string.Equals(stamp, user.SecurityStamp, StringComparison.Ordinal) ||
            await users.IsLockedOutAsync(user))
            return null;

        if (managed)
        {
            var hash = IdentitySessionEvents.SecretHash(ticket.Properties);
            return hash is not null && await database.AccountSessions.AnyAsync(row => row.UserId == id &&
                row.SecretHash == hash && row.RevokedAtUtc == null && row.ExpiresAtUtc > Now, cancellationToken)
                ? new Actor(user, mode, stamp, hash) : null;
        }

        var portal = user.Kind == UserKind.Staff ? LoginPortal.Staff : LoginPortal.Merchant;
        return principal.FindFirstValue(AccountAccess.PortalClaim) == portal.ToString() &&
            (mode == "rebind" && user.TwoFactorEnabled || mode == "enroll" && user.Kind == UserKind.Staff && !user.TwoFactorEnabled) &&
            ticket.Properties?.ExpiresUtc is { } expires && expires > time.GetUtcNow() &&
            principal.FindFirstValue(AccountAccess.ChallengeIdClaim) is { } challengeId && !await throttle.IsChallengeRevokedAsync(challengeId, cancellationToken)
                ? new Actor(user, mode, stamp, challengeId)
                : null;
    }

    private SetupState? ReadSetup(Actor? actor)
    {
        if (actor is null || !Context.Request.Cookies.TryGetValue(SetupCookie, out var blob))
            return null;
        try
        {
            var result = JsonSerializer.Deserialize<SetupState>(Protector.Unprotect(blob));
            return result is not null && result.UserId == actor.User.Id && result.Binding == actor.Binding &&
                result.Stamp == actor.Stamp && result.Mode == actor.Mode ? result : null;
        }
        catch (Exception error) when (error is CryptographicException or JsonException)
        {
            return null;
        }
    }

    private Task<bool> ValidEnrollmentAsync(long id, string digest, CancellationToken cancellationToken) =>
        database.StaffAuthenticatorEnrollments.AnyAsync(row => row.UserId == id && row.Digest == digest &&
            row.ExpiresAtUtc > Now, cancellationToken);

    private async Task<IReadOnlyList<string>> ReplaceCodesAsync(long id, CancellationToken cancellationToken)
    {
        await database.TwoFactorRecoveryCodes.Where(row => row.UserId == id).ExecuteDeleteAsync(cancellationToken);
        var codes = Enumerable.Range(0, 10).Select(_ => Convert.ToHexString(RandomNumberGenerator.GetBytes(16))).ToArray();
        database.TwoFactorRecoveryCodes.AddRange(codes.Select(code => new TwoFactorRecoveryCode
            { UserId = id, Digest = TwoFactorProofs.Digest(code) }));
        return codes.Select(code => string.Join('-', Enumerable.Range(0, 4).Select(index => code.Substring(index * 8, 8)))).ToArray();
    }

    private async Task<bool> RevokeAsync(RawnaqUser user, string action, CancellationToken cancellationToken)
    {
        if (!(await users.UpdateSecurityStampAsync(user)).Succeeded)
            return false;
        var now = Now;
        await database.AccountSessions.Where(row => row.UserId == user.Id && row.RevokedAtUtc == null)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.RevokedAtUtc, now), cancellationToken);
        Audit(user.Id, action);
        await database.SaveChangesAsync(cancellationToken);
        return true;
    }

    private void Audit(long id, string action) => database.TwoFactorAudit.Add(new TwoFactorAudit
        { UserId = id, ActorId = id, Action = action, AtUtc = Now });

    private async Task ClearCookiesAsync()
    {
        Context.Response.Cookies.Delete(SetupCookie, SetupCookieOptions(null));
        await Context.SignOutAsync(AccountAccess.ChallengeScheme);
        await Context.SignOutAsync(IdentityConstants.ApplicationScheme);
    }

    private static CookieOptions SetupCookieOptions() => SetupCookieOptions(SetupLifetime);

    private static CookieOptions SetupCookieOptions(TimeSpan? maxAge) => new()
    {
        Secure = true, HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/", MaxAge = maxAge
    };

    private sealed record Actor(RawnaqUser User, string Mode, string Stamp, string Binding);
    private sealed record SetupState(long UserId, string Binding, string Stamp, string Mode, string Key, string? EnrollmentDigest);
}
