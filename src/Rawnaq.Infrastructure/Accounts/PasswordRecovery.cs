using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Accounts;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure.Accounts;

internal sealed class PasswordRecovery(RawnaqDbContext database, UserManager<RawnaqUser> users,
    SignInManager<RawnaqUser> signIn, IHttpContextAccessor accessor, IEmailService email, TimeProvider clock,
    SensitiveVerificationGate gate, IdentityAttemptThrottle throttle)
    : IPasswordRecovery
{
    public Task RequestAsync(string address, Uri page, CancellationToken cancellationToken) =>
        IdentityAttemptThrottle.HasControlCharacters(address)
            ? Task.CompletedTask
            : ProcessAsync(address, page, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), false, cancellationToken);

    internal async Task ProcessAsync(string address, Uri page, string token, bool retryDelivery, CancellationToken cancellationToken)
    {
        if (!email.IsAvailable || IdentityAttemptThrottle.HasControlCharacters(address))
            return;
        var normalized = users.NormalizeEmail(address.Trim());
        if (string.IsNullOrEmpty(normalized) ||
            (!retryDelivery && !await throttle.AllowAsync($"recovery-email:{normalized}", 10, TimeSpan.FromMinutes(1), cancellationToken)))
            return;
        var candidate = await database.Users.AsNoTracking()
            .Where(user => user.NormalizedEmail == normalized).Select(user => (long?)user.Id).SingleOrDefaultAsync(cancellationToken);
        if (candidate is not { } id)
            return;

        var digest = Hash(token);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var user = await LockUserAsync(id, cancellationToken);
        if (!Eligible(user) || await database.IsIdentityDeletionHeldAsync(id, clock.GetUtcNow().UtcDateTime, cancellationToken))
            return;

        var now = clock.GetUtcNow().UtcDateTime;
        var existing = await database.RecoveryRequests.AsNoTracking()
            .SingleOrDefaultAsync(value => value.Digest == digest && value.UserId == id, cancellationToken);
        if (existing is not null)
        {
            if (existing.ClosedAtUtc is not null || existing.ExpiresAtUtc <= now ||
                !string.Equals(existing.SecurityStamp, user!.SecurityStamp, StringComparison.Ordinal))
                return;
            await transaction.CommitAsync(cancellationToken);
            await SendRecoveryAsync(user, page, token, retryDelivery, cancellationToken);
            return;
        }
        var recent = await database.RecoveryRequests.Where(value => value.UserId == id && value.RequestedAtUtc > now.AddHours(-1))
            .OrderByDescending(value => value.RequestedAtUtc).Select(value => value.RequestedAtUtc).Take(5).ToListAsync(cancellationToken);
        if (recent.Count >= 5 || (recent.Count != 0 && recent[0] > now.AddMinutes(-1)))
            return;

        await CloseRequestsAsync(id, now, cancellationToken);
        database.RecoveryRequests.Add(new RecoveryRequest
        {
            UserId = id, Digest = digest, SecurityStamp = user!.SecurityStamp!,
            RequestedAtUtc = now, ExpiresAtUtc = now.AddMinutes(30)
        });
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await SendRecoveryAsync(user, page, token, retryDelivery, cancellationToken);
    }

    private async Task SendRecoveryAsync(RawnaqUser user, Uri page, string token, bool retryDelivery, CancellationToken cancellationToken)
    {
        var message = new VerificationEmail(user.Email!, user.Locale, new UriBuilder(page) { Fragment = token }.Uri,
            AccountEmailKind.PasswordRecovery);
        if (!retryDelivery)
        {
            await DeliverAsync(message);
            return;
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        if (!await email.SendVerificationAsync(message, timeout.Token))
            throw new IOException("Recovery delivery was unsuccessful.");
    }

    public async Task<PasswordOutcome> ResetAsync(string token, string password, CancellationToken cancellationToken)
    {
        if (token.Length != 64 || !token.All(char.IsAsciiHexDigit))
            return PasswordOutcome.InvalidLink;
        if (string.IsNullOrWhiteSpace(password) || password.Length is < 12 or > 256 || IdentityAttemptThrottle.HasControlCharacters(password))
            return PasswordOutcome.InvalidPassword;
        var digest = Hash(token);
        var id = await database.RecoveryRequests.Where(value => value.Digest == digest)
            .Select(value => (long?)value.UserId).SingleOrDefaultAsync(cancellationToken);
        if (id is not { } userId)
            return PasswordOutcome.InvalidLink;

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var user = await LockUserAsync(userId, cancellationToken);
        var now = clock.GetUtcNow().UtcDateTime;
        var request = await database.RecoveryRequests.AsNoTracking().SingleOrDefaultAsync(value => value.Digest == digest, cancellationToken);
        if (!Eligible(user) || request is null || request.ClosedAtUtc is not null || request.ExpiresAtUtc <= now ||
            !string.Equals(request.SecurityStamp, user!.SecurityStamp, StringComparison.Ordinal) ||
            await database.IsIdentityDeletionHeldAsync(userId, now, cancellationToken))
            return PasswordOutcome.InvalidLink;

        var identityToken = await users.GeneratePasswordResetTokenAsync(user);
        if (!(await users.ResetPasswordAsync(user, identityToken, password)).Succeeded)
            return PasswordOutcome.InvalidPassword;
        await RevokeAsync(userId, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await NotifyAsync(user);
        return PasswordOutcome.Changed;
    }

    public async Task<PasswordOutcome> ChangeAsync(string current, string password, CancellationToken cancellationToken)
    {
        var context = accessor.HttpContext!;
        var ticket = await context.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        if (!ticket.Succeeded || !long.TryParse(users.GetUserId(ticket.Principal!), out var id) ||
            ticket.Properties?.ExpiresUtc is not { } expiry || IdentitySessionEvents.SecretHash(ticket.Properties) is not { } hash)
            return PasswordOutcome.InvalidCurrent;

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var user = await LockUserAsync(id, cancellationToken);
        var now = clock.GetUtcNow().UtcDateTime;
        if (!Eligible(user) || expiry <= clock.GetUtcNow() ||
            !string.Equals(ticket.Principal!.FindFirstValue(users.Options.ClaimsIdentity.SecurityStampClaimType),
                user!.SecurityStamp, StringComparison.Ordinal) ||
            await database.IsIdentityDeletionHeldAsync(id, now, cancellationToken) ||
            !await database.AccountSessions.AnyAsync(value => value.UserId == id && value.SecretHash == hash &&
                value.RevokedAtUtc == null && value.ExpiresAtUtc > now, cancellationToken))
            return PasswordOutcome.InvalidCurrent;
        var verification = await gate.VerifyAuthenticatedAsync(user, current, null, requireMfaWhenEnabled: false,
            checkPassword: true, cancellationToken);
        if (verification != VerificationStatus.Succeeded)
        {
            await transaction.CommitAsync(cancellationToken);
            if (verification == VerificationStatus.SessionRevoked)
                await gate.SignOutApplicationAsync();
            return PasswordOutcome.InvalidCurrent;
        }
        if (string.IsNullOrWhiteSpace(password) || password.Length is < 12 or > 256 || IdentityAttemptThrottle.HasControlCharacters(password))
            return PasswordOutcome.InvalidPassword;
        if (await users.CheckPasswordAsync(user, password))
            return PasswordOutcome.SamePassword;
        if (!(await users.ChangePasswordAsync(user, current, password)).Succeeded)
            return PasswordOutcome.InvalidPassword;

        await RevokeAsync(id, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        var properties = new AuthenticationProperties { ExpiresUtc = expiry, IsPersistent = ticket.Properties.IsPersistent };
        properties.Items[IdentitySessionEvents.OriginalDeadline] = "1";
        var mfa = ticket.Principal.HasClaim("amr", "mfa") ? new[] { new Claim("amr", "mfa") } : [];
        await signIn.SignInWithClaimsAsync(user, properties, mfa);
        await NotifyAsync(user);
        return PasswordOutcome.Changed;
    }

    private async Task<RawnaqUser?> LockUserAsync(long id, CancellationToken cancellationToken)
    {
        await database.Database.ExecuteSqlInterpolatedAsync($"SELECT Id FROM AspNetUsers WHERE Id = {id} FOR UPDATE", cancellationToken);
        return await database.Users.SingleOrDefaultAsync(value => value.Id == id, cancellationToken);
    }

    private Task<int> CloseRequestsAsync(long id, DateTime now, CancellationToken cancellationToken) =>
        database.RecoveryRequests.Where(value => value.UserId == id && value.ClosedAtUtc == null)
            .ExecuteUpdateAsync(update => update.SetProperty(value => value.ClosedAtUtc, now), cancellationToken);

    private async Task RevokeAsync(long id, DateTime now, CancellationToken cancellationToken)
    {
        await CloseRequestsAsync(id, now, cancellationToken);
        await database.AccountSessions.Where(value => value.UserId == id && value.RevokedAtUtc == null)
            .ExecuteUpdateAsync(update => update.SetProperty(value => value.RevokedAtUtc, now), cancellationToken);
    }

    private Task NotifyAsync(RawnaqUser user) => DeliverAsync(new(user.Email!, user.Locale, null, AccountEmailKind.PasswordChanged));

    private async Task DeliverAsync(VerificationEmail message)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await email.SendVerificationAsync(message, timeout.Token);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Delivery occurs after commit. Provider failures must not change the public response or expose the message.
        }
    }

    private static bool Eligible(RawnaqUser? user) =>
        user is { IsActive: true, EmailConfirmed: true, SecurityStamp: not null } &&
        user.Kind is UserKind.Merchant or UserKind.Staff;
    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token)));
}
