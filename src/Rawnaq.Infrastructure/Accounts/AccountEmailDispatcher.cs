using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Rawnaq.Application.Accounts;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure.Accounts;

internal sealed class AccountEmailDispatcher(RawnaqDbContext database, IDataProtectionProvider protection,
    IEmailService email, TimeProvider clock, ILogger<AccountEmailDispatcher> logger)
{
    private const string Purpose = "Rawnaq.Account.EmailDelivery.v1";
    private const int MaximumAttempts = 8;

    internal static AccountEmailDelivery Create(IDataProtectionProvider protection, DateTime now,
        VerificationEmail message, string? requestDigest = null)
    {
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        return new AccountEmailDelivery { Id = id, AvailableAtUtc = now, RequestDigest = requestDigest,
            ProtectedPayload = protection.CreateProtector(Purpose, id).Protect(
                JsonSerializer.Serialize(message with { DeliveryKey = id })) };
    }

    public async Task DispatchAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await database.EmailChangeRequests.Where(request => request.ExpiresAtUtc <= now ||
            !database.Users.Any(user => user.Id == request.UserId && user.IsActive &&
                user.SecurityStamp == request.SecurityStamp)).ExecuteDeleteAsync(cancellationToken);
        await database.AccountEmailDeliveries.Where(job => job.RequestDigest != null &&
            !database.EmailChangeRequests.Any(request => request.Digest == job.RequestDigest && request.ExpiresAtUtc > now))
            .ExecuteDeleteAsync(cancellationToken);
        if (!email.IsAvailable)
            return;
        var due = database.AccountEmailDeliveries.Where(job => job.AvailableAtUtc <= now && job.Attempts < MaximumAttempts &&
            (job.LeaseUntilUtc == null || job.LeaseUntilUtc <= now));
        var ids = await due.OrderBy(job => job.AvailableAtUtc).ThenBy(job => job.Id)
            .Select(job => job.Id).Take(8).ToListAsync(cancellationToken);
        foreach (var id in ids)
        {
            var lease = Guid.NewGuid();
            var expires = clock.GetUtcNow().UtcDateTime.AddMinutes(1);
            if (await due.Where(job => job.Id == id).ExecuteUpdateAsync(update =>
                update.SetProperty(job => job.LeaseId, lease).SetProperty(job => job.LeaseUntilUtc, expires)
                    .SetProperty(job => job.Attempts, job => job.Attempts + 1), cancellationToken) == 1)
                await DeliverAsync(id, lease, cancellationToken);
        }
    }

    private async Task DeliverAsync(string id, Guid lease, CancellationToken cancellationToken)
    {
        var owned = database.AccountEmailDeliveries.Where(job => job.Id == id && job.LeaseId == lease);
        var job = await owned.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (job is null)
            return;
        var delivered = false;
        try
        {
            var payload = protection.CreateProtector(Purpose, id).Unprotect(job.ProtectedPayload);
            var message = JsonSerializer.Deserialize<VerificationEmail>(payload)!;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            delivered = await email.SendVerificationAsync(message, timeout.Token);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Account email delivery failed.");
        }
        if (delivered)
            await owned.ExecuteDeleteAsync(cancellationToken);
        else
        {
            if (job.Attempts >= MaximumAttempts)
                logger.LogWarning("Account email delivery has exhausted automatic retries.");
            var retry = clock.GetUtcNow().UtcDateTime.AddSeconds(5 * (1 << job.Attempts));
            await owned.ExecuteUpdateAsync(update => update.SetProperty(row => row.AvailableAtUtc, retry)
                .SetProperty(row => row.LeaseId, (Guid?)null).SetProperty(row => row.LeaseUntilUtc, (DateTime?)null),
                cancellationToken);
        }
    }
}

internal sealed class AccountEmailWorker(IServiceScopeFactory scopes, TimeProvider clock,
    ILogger<AccountEmailWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2), clock);
        var ready = false;
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                if (!ready)
                {
                    var database = scope.ServiceProvider.GetRequiredService<RawnaqDbContext>();
                    ready = (await database.Database.GetAppliedMigrationsAsync(stoppingToken))
                        .Any(name => name.EndsWith("_AccountSettingsAndDeletion", StringComparison.Ordinal));
                }
                if (ready)
                    await scope.ServiceProvider.GetRequiredService<AccountEmailDispatcher>().DispatchAsync(stoppingToken);
            }
            catch (Exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Account email outbox is unavailable; delivery will be retried.");
                await Task.Delay(TimeSpan.FromSeconds(15), clock, stoppingToken);
            }
        }
    }
}
