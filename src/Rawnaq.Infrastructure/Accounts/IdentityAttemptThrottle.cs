using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Rawnaq.Application.Accounts;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure.Accounts;

internal sealed class IdentityAttemptThrottle(TimeProvider clock, IServiceScopeFactory scopes, IHostEnvironment? environment = null) : ISharedAttemptLimit
{
    internal static readonly TimeSpan ChallengeLifetime = TimeSpan.FromMinutes(5);
    private const int MaxChallengeFailures = 3;
    private readonly ConcurrentDictionary<string, WindowState> windows = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ChallengeState> challenges = new(StringComparer.Ordinal);
    private long operationCount;
    private long databaseOperations;

    public async Task<bool> AllowAsync(string key, int limit, TimeSpan duration, CancellationToken cancellationToken) =>
        await CountAsync(key, duration, 1, limit + 1, cancellationToken) is not { } count
            ? Allow(key, limit, duration) : count <= limit;

    public async Task<bool> IsLimitedAsync(string key, int limit, TimeSpan duration, CancellationToken cancellationToken) =>
        await CountAsync(key, duration, 0, limit, cancellationToken) is not { } count
            ? IsLimited(key, limit, duration) : count >= limit;

    public async Task RecordFailureAsync(string key, TimeSpan duration, CancellationToken cancellationToken)
    {
        if (await CountAsync(key, duration, 1, int.MaxValue - 1, cancellationToken) is null)
            RecordFailure(key, duration);
    }

    public async Task<bool> IsChallengeRevokedAsync(string challengeId, CancellationToken cancellationToken) =>
        await CountAsync("challenge:" + challengeId, ChallengeLifetime, 0, MaxChallengeFailures, cancellationToken)
            is not { } count ? IsChallengeRevoked(challengeId) : count >= MaxChallengeFailures;

    public async Task<bool> RecordChallengeFailureAsync(string challengeId, CancellationToken cancellationToken) =>
        await CountAsync("challenge:" + challengeId, ChallengeLifetime, 1, MaxChallengeFailures, cancellationToken)
            is not { } count ? RecordChallengeFailure(challengeId) : count >= MaxChallengeFailures;

    public async Task RevokeChallengeAsync(string challengeId, CancellationToken cancellationToken)
    {
        if (await CountAsync("challenge:" + challengeId, ChallengeLifetime, MaxChallengeFailures, MaxChallengeFailures,
                cancellationToken) is null)
            RevokeChallenge(challengeId);
    }

    private async Task<int?> CountAsync(string key, TimeSpan duration, int increment, int cap, CancellationToken cancellationToken)
    {
        // Counter writes use a separate transaction so rejected account operations cannot roll them back.
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<RawnaqDbContext>();
        if (string.IsNullOrWhiteSpace(database.Database.GetConnectionString()))
        {
            if (environment is not null && (environment.IsDevelopment() || environment.IsEnvironment("Testing")))
                return null;
            throw new InvalidOperationException("Shared identity security state requires the configured database.");
        }
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        var now = clock.GetUtcNow().UtcDateTime;
        if (increment == 0)
            return await database.AttemptWindows.Where(row => row.Digest == digest && row.ExpiresAtUtc > now)
                .Select(row => row.Attempts).SingleOrDefaultAsync(cancellationToken);
        if (Interlocked.Increment(ref databaseOperations) % 256 == 0)
            await database.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM IdentityAttemptWindows WHERE ExpiresAtUtc <= {now} ORDER BY ExpiresAtUtc LIMIT 256", cancellationToken);
        var expiry = now + duration;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO IdentityAttemptWindows (Digest, Attempts, ExpiresAtUtc)
            VALUES ({digest}, {increment}, {expiry})
            ON DUPLICATE KEY UPDATE
                Attempts = IF(ExpiresAtUtc <= {now}, {increment}, LEAST(Attempts + {increment}, {cap})),
                ExpiresAtUtc = IF(ExpiresAtUtc <= {now}, {expiry}, ExpiresAtUtc)
            """, cancellationToken);
        var count = await database.AttemptWindows.Where(row => row.Digest == digest)
            .Select(row => row.Attempts).SingleAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return count;
    }

    public bool Allow(string key, int limit, TimeSpan duration)
    {
        if (Interlocked.Increment(ref operationCount) % 256 == 0)
            PruneExpired(clock.GetUtcNow());

        var now = clock.GetUtcNow();
        var state = windows.GetOrAdd(key, _ => new WindowState(now));
        lock (state)
        {
            if (now - state.WindowStart >= duration)
            {
                state.WindowStart = now;
                state.Count = 0;
            }
            if (state.Count >= limit)
                return false;
            state.Count++;
            return true;
        }
    }

    public bool IsLimited(string key, int limit, TimeSpan duration)
    {
        if (!windows.TryGetValue(key, out var state))
            return false;
        var now = clock.GetUtcNow();
        lock (state)
        {
            return now - state.WindowStart < duration && state.Count >= limit;
        }
    }

    public void RecordFailure(string key, TimeSpan duration)
    {
        var now = clock.GetUtcNow();
        var state = windows.GetOrAdd(key, _ => new WindowState(now));
        lock (state)
        {
            if (now - state.WindowStart >= duration)
            {
                state.WindowStart = now;
                state.Count = 0;
            }
            state.Count++;
        }
    }

    public bool IsChallengeRevoked(string challengeId) =>
        challenges.TryGetValue(challengeId, out var state) && state.Failures >= MaxChallengeFailures;

    public bool RecordChallengeFailure(string challengeId)
    {
        var now = clock.GetUtcNow();
        var state = challenges.AddOrUpdate(challengeId, new ChallengeState(1, now + ChallengeLifetime),
            (_, current) => current.Failures >= MaxChallengeFailures ? current : current with { Failures = current.Failures + 1 });
        return state.Failures >= MaxChallengeFailures;
    }

    public void RevokeChallenge(string challengeId) =>
        challenges[challengeId] = new ChallengeState(MaxChallengeFailures, clock.GetUtcNow() + ChallengeLifetime);

    public static bool HasControlCharacters(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return false;
        foreach (var ch in value)
        {
            if (char.IsControl(ch))
                return true;
        }
        return false;
    }

    private void PruneExpired(DateTimeOffset now)
    {
        foreach (var entry in windows)
        {
            lock (entry.Value)
            {
                if (now - entry.Value.WindowStart >= TimeSpan.FromMinutes(15))
                    windows.TryRemove(entry);
            }
        }
        foreach (var entry in challenges)
        {
            if (entry.Value.ExpiresAt <= now)
                challenges.TryRemove(entry);
        }
    }

    private sealed record ChallengeState(int Failures, DateTimeOffset ExpiresAt);

    private sealed class WindowState(DateTimeOffset start)
    {
        public DateTimeOffset WindowStart = start;
        public int Count;
    }
}
