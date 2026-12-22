using System.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Accounts;
using Rawnaq.Domain.Accounts;
using Rawnaq.Infrastructure.Accounts;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure.Processing;

internal sealed class ProcessingRetentionNotices(RawnaqDbContext database, IDataProtectionProvider protection, TimeProvider time)
{
    private DbSet<AiAssetNotice> Notices => database.Set<AiAssetNotice>();

    internal async Task ScheduleAsync(CancellationToken token)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var weekDue = now.AddDays(-23);
        var dayDue = now.AddDays(-29);
        var earlierSent = now.AddDays(-6);
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        await database.Database.ExecuteSqlRawAsync("SELECT Id FROM AiQueueGate WHERE Id = 1 FOR UPDATE", token);
        var jobs = await database.Set<AiJob>().AsNoTracking().Where(job => job.AccountId != null && job.EndedUtc <= weekDue &&
            database.Set<AiOperation>().Any(row => row.JobId == job.Id && row.ResultKey != null) &&
            (!Notices.Any(row => row.JobId == job.Id && row.Days == 7) || job.EndedUtc <= dayDue &&
                Notices.Any(row => row.JobId == job.Id && row.Days == 7 && row.SentUtc <= earlierSent) &&
                !Notices.Any(row => row.JobId == job.Id && row.Days == 1)))
            .OrderBy(job => job.EndedUtc).ThenBy(job => job.Id).Select(job => new { job.Id, job.AccountId }).Take(64).ToListAsync(token);
        foreach (var job in jobs)
        {
            var recipient = await (from member in database.MerchantMemberships.AsNoTracking()
                                   join user in database.Users.AsNoTracking() on member.UserId equals user.Id
                                   where member.AccountId == job.AccountId && member.Role == MerchantRole.Owner &&
                                       member.IsActive && member.Status == MerchantMembershipStatus.Active &&
                                       user.IsActive && user.EmailConfirmed && user.Email != null
                                   orderby user.Id
                                   select new { user.Id, user.Email, user.Locale }).FirstOrDefaultAsync(token);
            if (recipient is null) continue;
            var days = await Notices.AnyAsync(row => row.JobId == job.Id && row.Days == 7, token) ? 1 : 7;
            Notices.Add(new() { JobId = job.Id, Days = days, RecipientId = recipient.Id });
            database.AccountEmailDeliveries.Add(AccountEmailDispatcher.Create(protection, now, new VerificationEmail(recipient.Email!,
                recipient.Locale.StartsWith("ar", StringComparison.OrdinalIgnoreCase) ? "ar" : "en", null,
                AccountEmailKind.ProcessingRetentionNotice, ProcessingJob: job.Id, RetentionDays: days)));
        }
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
    }

    internal Task<bool> CanDeliverAsync(Guid job, int days, string address, CancellationToken token) =>
        (from notice in Notices
         join record in database.Set<AiJob>() on notice.JobId equals record.Id
         join user in database.Users on notice.RecipientId equals user.Id
         where notice.JobId == job && notice.Days == days && notice.SentUtc == null && record.EndedUtc != null &&
             user.IsActive && user.EmailConfirmed && user.Email == address &&
             database.ActiveMerchantMemberships(user.Id).Any(row => row.AccountId == record.AccountId && row.Role == MerchantRole.Owner)
         select notice.JobId).AnyAsync(token);

    internal Task<int> MarkDeliveredAsync(Guid job, int days, DateTime sentUtc, CancellationToken token) =>
        Notices.Where(row => row.JobId == job && row.Days == days && row.SentUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.SentUtc, sentUtc), token);
}
