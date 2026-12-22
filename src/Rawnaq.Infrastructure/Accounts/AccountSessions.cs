using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Accounts;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure.Accounts;

internal sealed class AccountSessions(RawnaqDbContext database, IHttpContextAccessor accessor,
    UserManager<RawnaqUser> users, TimeProvider clock) : IAccountSessions
{
    public async Task<IReadOnlyList<AccountSessionInfo>> ListAsync(CancellationToken cancellationToken)
    {
        var (id, hash) = await CurrentAsync(cancellationToken);
        if (id is null)
            return [];

        return await database.AccountSessions.AsNoTracking().Where(value => value.UserId == id)
            .OrderByDescending(value => value.CreatedAtUtc)
            .Select(value => new AccountSessionInfo(value.Id, value.CreatedAtUtc, value.LastActiveAtUtc, value.ExpiresAtUtc,
                value.RevokedAtUtc, value.Device, value.Browser, value.SecretHash == hash)).ToListAsync(cancellationToken);
    }

    public async Task<SessionRevocation> RevokeAsync(Guid? sessionId, CancellationToken cancellationToken)
    {
        var (id, hash) = await CurrentAsync(cancellationToken);
        if (id is null)
            return SessionRevocation.Unavailable;

        var now = clock.GetUtcNow().UtcDateTime;
        var records = database.AccountSessions.Where(value => value.UserId == id && value.RevokedAtUtc == null);
        if (sessionId is { } target)
            records = records.Where(value => value.Id == target);

        var current = await records.AnyAsync(value => value.SecretHash == hash, cancellationToken);
        var count = await records.ExecuteUpdateAsync(update => update.SetProperty(value => value.RevokedAtUtc, now), cancellationToken);
        return count == 0 ? SessionRevocation.Unavailable : current ? SessionRevocation.SignedOut : SessionRevocation.Revoked;
    }

    private async Task<(long? UserId, string? Hash)> CurrentAsync(CancellationToken cancellationToken)
    {
        var ticket = await accessor.HttpContext!.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        if (!ticket.Succeeded || ticket.Principal is not { } principal ||
            !long.TryParse(users.GetUserId(principal), out var id) ||
            IdentitySessionEvents.SecretHash(ticket.Properties) is not { } hash)
            return default;

        var now = clock.GetUtcNow().UtcDateTime;
        return await database.AccountSessions.AsNoTracking().AnyAsync(value =>
            value.UserId == id && value.SecretHash == hash && value.RevokedAtUtc == null && value.ExpiresAtUtc > now,
            cancellationToken) ? (id, hash) : default;
    }
}
