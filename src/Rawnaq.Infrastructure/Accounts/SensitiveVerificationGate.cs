using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure.Accounts;

internal enum VerificationStatus { Succeeded, Failed, SessionRevoked }

internal sealed class SensitiveVerificationGate(RawnaqDbContext database, UserManager<RawnaqUser> users,
    IHttpContextAccessor accessor, TwoFactorProofs proofs, IdentityAttemptThrottle throttle, TimeProvider clock)
{
    internal const int MaxSessionVerificationFailures = 5;
    internal const int MaxIdentityFailureWindowCount = 8;
    private static readonly TimeSpan IdentityFailureWindow = TimeSpan.FromMinutes(5);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private HttpContext Context => accessor.HttpContext!;

    public async Task<VerificationStatus> VerifyAuthenticatedAsync(RawnaqUser user, string password, string? code,
        bool requireMfaWhenEnabled, bool checkPassword, CancellationToken cancellationToken)
    {
        var failureKey = $"verify-fail-user:{user.Id}";
        var ticket = await Context.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        var hash = IdentitySessionEvents.SecretHash(ticket.Properties);
        if (hash is null)
            return VerificationStatus.SessionRevoked;

        var now = Now;
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT Id FROM AccountSessions WHERE UserId={user.Id} AND SecretHash={hash} FOR UPDATE", cancellationToken);
        var session = await database.AccountSessions.SingleOrDefaultAsync(row =>
            row.UserId == user.Id && row.SecretHash == hash && row.RevokedAtUtc == null && row.ExpiresAtUtc > now, cancellationToken);
        if (session is null || (user.Kind == UserKind.Staff && session.LastActiveAtUtc <= now.AddMinutes(-30)))
            return VerificationStatus.SessionRevoked;

        if (await throttle.IsLimitedAsync(failureKey, MaxIdentityFailureWindowCount, IdentityFailureWindow, cancellationToken))
        {
            session.RevokedAtUtc = now;
            await database.SaveChangesAsync(cancellationToken);
            return VerificationStatus.SessionRevoked;
        }
        var valid = !await users.IsLockedOutAsync(user);
        if (valid && checkPassword)
            valid = password.Length is > 0 and <= 1024 && !IdentityAttemptThrottle.HasControlCharacters(password) &&
                await users.CheckPasswordAsync(user, password);
        if (valid && requireMfaWhenEnabled && user.TwoFactorEnabled)
            valid = code is not null && await proofs.ConsumeAuthenticatorAsync(user, code, cancellationToken);

        if (valid)
        {
            if (session.FailedVerifications != 0)
            {
                session.FailedVerifications = 0;
                await database.SaveChangesAsync(cancellationToken);
            }
            return VerificationStatus.Succeeded;
        }

        await throttle.RecordFailureAsync(failureKey, IdentityFailureWindow, cancellationToken);
        session.FailedVerifications++;
        var revoked = session.FailedVerifications >= MaxSessionVerificationFailures;
        if (revoked)
            session.RevokedAtUtc = now;
        await database.SaveChangesAsync(cancellationToken);
        return revoked ? VerificationStatus.SessionRevoked : VerificationStatus.Failed;
    }

    public async Task<VerificationStatus> RecordAuthenticatedFailureAfterRollbackAsync(long userId, CancellationToken cancellationToken)
    {
        await throttle.RecordFailureAsync($"verify-fail-user:{userId}", IdentityFailureWindow, cancellationToken);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await proofs.LockUserAsync(userId, cancellationToken);
        var ticket = await Context.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        var hash = IdentitySessionEvents.SecretHash(ticket.Properties);
        if (hash is null)
            return VerificationStatus.SessionRevoked;

        var now = Now;
        var session = await database.AccountSessions.SingleOrDefaultAsync(row =>
            row.UserId == userId && row.SecretHash == hash && row.RevokedAtUtc == null && row.ExpiresAtUtc > now, cancellationToken);
        if (session is null)
            return VerificationStatus.SessionRevoked;

        session.FailedVerifications++;
        var revoked = session.FailedVerifications >= MaxSessionVerificationFailures;
        if (revoked)
            session.RevokedAtUtc = now;
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (revoked)
            await Context.SignOutAsync(IdentityConstants.ApplicationScheme);
        return revoked ? VerificationStatus.SessionRevoked : VerificationStatus.Failed;
    }

    public Task SignOutApplicationAsync() => Context.SignOutAsync(IdentityConstants.ApplicationScheme);
}
