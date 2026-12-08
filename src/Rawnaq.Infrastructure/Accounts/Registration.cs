using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using MySql.Data.MySqlClient;
using Rawnaq.Application.Accounts;
using Rawnaq.Domain.Accounts;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure.Accounts;

internal sealed class Registration(RawnaqDbContext database, UserManager<RawnaqUser> users,
    IEmailService email, TimeProvider clock, IdentityAttemptThrottle throttle) : IRegistration
{
    public async Task RegisterAsync(MerchantRegistration request, Uri confirmationPage, CancellationToken cancellationToken)
    {
        if (IdentityAttemptThrottle.HasControlCharacters(request.Name) ||
            IdentityAttemptThrottle.HasControlCharacters(request.Email) ||
            IdentityAttemptThrottle.HasControlCharacters(request.Password))
            return;
        var address = request.Email.Trim();
        var account = new Account();
        var user = new RawnaqUser
        {
            Kind = UserKind.Merchant, Email = address, UserName = address,
            DisplayName = request.Name.Trim(), Locale = request.Locale
        };
        VerificationOutbox outbox;

        try
        {
            await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
            database.Accounts.Add(account);
            var result = await users.CreateAsync(user, request.Password);
            if (!result.Succeeded)
                return;

            var now = clock.GetUtcNow().UtcDateTime;
            database.MerchantMemberships.Add(new MerchantMembership { AccountId = account.Id, UserId = user.Id,
                Role = MerchantRole.Owner, JoinedAtUtc = now });
            database.RegistrationConsents.Add(new RegistrationConsent
            {
                UserId = user.Id, TermsVersion = request.TermsVersion, PrivacyVersion = request.PrivacyVersion,
                AcceptedAtUtc = now
            });
            outbox = new VerificationOutbox { UserId = user.Id, RequestedAtUtc = now };
            database.VerificationOutbox.Add(outbox);
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.GetBaseException() is MySqlException { Number: 1062 })
        {
            return;
        }
        finally
        {
            database.ChangeTracker.Clear();
        }

        await DeliverAsync(user, outbox, confirmationPage, cancellationToken);
    }

    public async Task ResendAsync(string address, Uri confirmationPage, CancellationToken cancellationToken)
    {
        if (IdentityAttemptThrottle.HasControlCharacters(address))
            return;
        var normalized = users.NormalizeEmail(address.Trim());
        if (string.IsNullOrEmpty(normalized) || !await throttle.AllowAsync($"resend-email:{normalized}", 10, TimeSpan.FromMinutes(1), cancellationToken))
            return;
        RawnaqUser? user;
        VerificationOutbox outbox;
        await using (var transaction = await database.Database.BeginTransactionAsync(cancellationToken))
        {
            // Acquire the merchant row before checking the delivery window, including on other app instances.
            await database.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT Id FROM AspNetUsers WHERE NormalizedEmail = {normalized} FOR UPDATE", cancellationToken);
            user = await database.Users.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.NormalizedEmail == normalized
                && candidate.Kind == UserKind.Merchant && candidate.IsActive && !candidate.EmailConfirmed
                && database.MerchantMemberships.Any(membership => membership.UserId == candidate.Id &&
                    membership.IsActive && membership.Status == MerchantMembershipStatus.Active &&
                    database.Accounts.Any(account => account.Id == membership.AccountId && account.IsActive)), cancellationToken);
            if (user is null)
                return;

            var now = clock.GetUtcNow().UtcDateTime;
            var lastHour = now.AddHours(-1);
            var requests = await database.VerificationOutbox.AsNoTracking()
                .Where(item => item.UserId == user.Id && item.RequestedAtUtc > lastHour)
                .OrderByDescending(item => item.RequestedAtUtc).Select(item => item.RequestedAtUtc)
                .Take(5).ToListAsync(cancellationToken);
            if (requests.Count >= 5 || (requests.Count > 0 && requests[0] > now.AddMinutes(-1)))
                return;

            outbox = new VerificationOutbox { UserId = user.Id, RequestedAtUtc = now };
            database.VerificationOutbox.Add(outbox);
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        await DeliverAsync(user, outbox, confirmationPage, cancellationToken);
    }

    public async Task<bool> ConfirmAsync(long userId, string token, CancellationToken cancellationToken)
    {
        string decoded;
        try
        {
            decoded = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(token));
        }
        catch (FormatException)
        {
            return false;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT Id FROM AspNetUsers WHERE Id = {userId} FOR UPDATE", cancellationToken);
        var user = await database.Users.SingleOrDefaultAsync(candidate => candidate.Id == userId &&
            candidate.Kind == UserKind.Merchant && candidate.IsActive && !candidate.EmailConfirmed &&
            database.MerchantMemberships.Any(membership => membership.UserId == candidate.Id &&
                membership.IsActive && membership.Status == MerchantMembershipStatus.Active &&
                database.Accounts.Any(account => account.Id == membership.AccountId && account.IsActive)), cancellationToken);
        if (user is null || !(await users.ConfirmEmailAsync(user, decoded)).Succeeded)
            return false;
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private async Task DeliverAsync(RawnaqUser user, VerificationOutbox outbox, Uri page, CancellationToken cancellationToken)
    {
        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        // Fragments stay client-side until submitted in the antiforgery-protected confirmation form.
        var link = new UriBuilder(page)
        {
            Fragment = user.Id.ToString(CultureInfo.InvariantCulture) + "." +
                WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token))
        }.Uri;
        if (!await email.SendVerificationAsync(new VerificationEmail(user.Email!, user.Locale, link), cancellationToken))
            return;

        await database.VerificationOutbox.Where(item => item.Id == outbox.Id)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.SentAtUtc, clock.GetUtcNow().UtcDateTime),
                cancellationToken);
    }
}
