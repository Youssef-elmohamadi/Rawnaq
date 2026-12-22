using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Rawnaq.Application.Accounts;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure.Accounts;

internal sealed class MerchantInvitationDispatcher(RawnaqDbContext database, IDataProtectionProvider protection,
    IEmailService email, TimeProvider clock, ILogger<MerchantInvitationDispatcher> logger)
{
    internal const string Purpose = "Rawnaq.MerchantInvitationDelivery.v1";

    public async Task DispatchAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await database.MerchantInvitationDeliveries
            .Where(job => database.MerchantInvitations.Any(invitation => invitation.Id == job.InvitationId &&
                (invitation.ClosedAtUtc != null || invitation.ExpiresAtUtc <= now || invitation.Digest != job.Digest)))
            .ExecuteDeleteAsync(cancellationToken);
        if (!email.IsAvailable)
            return;

        var due = database.MerchantInvitationDeliveries.Where(job => job.AvailableAtUtc <= now &&
            (job.LeaseUntilUtc == null || job.LeaseUntilUtc <= now));
        var ids = await due.OrderBy(job => job.AvailableAtUtc).ThenBy(job => job.InvitationId)
            .Select(job => job.InvitationId).Take(8).ToListAsync(cancellationToken);
        foreach (var id in ids)
        {
            var lease = Guid.NewGuid();
            var leasedUntil = clock.GetUtcNow().UtcDateTime.AddMinutes(1);
            if (await due.Where(job => job.InvitationId == id).ExecuteUpdateAsync(update =>
                update.SetProperty(job => job.LeaseId, lease).SetProperty(job => job.LeaseUntilUtc, leasedUntil)
                    .SetProperty(job => job.Attempts, job => job.Attempts + 1), cancellationToken) == 1)
                await DeliverAsync(id, lease, cancellationToken);
        }
    }

    private async Task DeliverAsync(long id, Guid lease, CancellationToken cancellationToken)
    {
        var owned = database.MerchantInvitationDeliveries.Where(job => job.InvitationId == id && job.LeaseId == lease);
        var now = clock.GetUtcNow().UtcDateTime;
        var candidate = await (from job in owned.AsNoTracking()
                               join invite in database.MerchantInvitations.AsNoTracking() on job.InvitationId equals invite.Id
                               join issuer in database.MerchantMemberships.AsNoTracking()
                                   on new { invite.AccountId, UserId = invite.IssuerId } equals new { issuer.AccountId, issuer.UserId }
                               join account in database.Accounts on invite.AccountId equals account.Id
                               join user in database.Users on invite.IssuerId equals user.Id
                               where invite.ClosedAtUtc == null && invite.ExpiresAtUtc > now && invite.Digest == job.Digest &&
                                   issuer.IsActive && account.IsActive && user.IsActive && user.EmailConfirmed && user.Kind == UserKind.Merchant
                               select new { Job = job, Invite = invite, IssuerRole = issuer.Role }).SingleOrDefaultAsync(cancellationToken);
        if (candidate is null || !MerchantPermissions.CanManage(candidate.IssuerRole, candidate.Invite.Role))
        {
            await owned.ExecuteDeleteAsync(cancellationToken);
            return;
        }

        var delivered = false;
        try
        {
            var link = protection.CreateProtector(Purpose).Unprotect(candidate.Job.ProtectedLink);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            delivered = await email.SendVerificationAsync(new VerificationEmail(candidate.Invite.Address,
                candidate.Job.Locale, new Uri(link), AccountEmailKind.MerchantInvitation, DeliveryKey: candidate.Job.Digest),
                timeout.Token);
        }
        catch (CryptographicException)
        {
            logger.LogWarning("Invitation delivery payload was unreadable; delivery will be retried until expiry.");
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Invitation delivery failed and will be retried.");
        }

        if (delivered)
            await owned.ExecuteDeleteAsync(cancellationToken);
        else
        {
            var retryAt = clock.GetUtcNow().UtcDateTime.AddSeconds(5 * (1 << Math.Min(candidate.Job.Attempts - 1, 9)));
            await owned.ExecuteUpdateAsync(update => update.SetProperty(job => job.AvailableAtUtc, retryAt)
                .SetProperty(job => job.LeaseId, (Guid?)null).SetProperty(job => job.LeaseUntilUtc, (DateTime?)null),
                cancellationToken);
        }
    }
}

internal sealed class MerchantInvitationWorker(IServiceScopeFactory scopes, TimeProvider clock,
    ILogger<MerchantInvitationWorker> logger) : BackgroundService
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
                    if (string.IsNullOrWhiteSpace(database.Database.GetConnectionString()))
                        continue;
                    ready = (await database.Database.GetAppliedMigrationsAsync(stoppingToken))
                        .Any(name => name.EndsWith("_MerchantInvitationOutbox", StringComparison.Ordinal));
                }
                if (ready)
                    await scope.ServiceProvider.GetRequiredService<MerchantInvitationDispatcher>().DispatchAsync(stoppingToken);
            }
            catch (Exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Invitation outbox is unavailable; delivery will be retried.");
                await Task.Delay(TimeSpan.FromSeconds(15), clock, stoppingToken);
            }
        }
    }
}
