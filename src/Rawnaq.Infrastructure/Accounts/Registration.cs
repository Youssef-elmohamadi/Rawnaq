using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Accounts;
using Rawnaq.Domain.Accounts;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure.Accounts;

internal sealed class Registration(RawnaqDbContext database, UserManager<RawnaqUser> users,
    IDataProtectionProvider protection, TimeProvider clock, IdentityAttemptThrottle throttle) : IRegistration
{
    public async Task<RegistrationOutcome> RegisterAsync(MerchantRegistration request, Uri confirmationPage, CancellationToken cancellationToken)
    {
        var address = request.Email.Trim();
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 160 ||
            IdentityAttemptThrottle.HasControlCharacters(request.Name))
            return RegistrationOutcome.InvalidName;
        var allowed = users.Options.User.AllowedUserNameCharacters;
        if (string.IsNullOrEmpty(address) || address.Length > 256 || IdentityAttemptThrottle.HasControlCharacters(request.Email) ||
            !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(address) ||
            (!string.IsNullOrEmpty(allowed) && address.Any(ch => !allowed.Contains(ch))))
            return RegistrationOutcome.InvalidEmail;
        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length is < 12 or > 256 ||
            IdentityAttemptThrottle.HasControlCharacters(request.Password))
            return RegistrationOutcome.InvalidPassword;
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
            {
                // Duplicate identities of every kind receive the same public next steps.
                if (result.Errors.Any(e => e.Code is "DuplicateEmail" or "DuplicateUserName"))
                    return RegistrationOutcome.Accepted;
                if (result.Errors.Any(e => e.Code.StartsWith("Password", StringComparison.Ordinal)))
                    return RegistrationOutcome.InvalidPassword;
                if (result.Errors.Any(e => e.Code is "InvalidEmail" or "InvalidUserName"))
                    return RegistrationOutcome.InvalidEmail;
                return RegistrationOutcome.Unavailable;
            }

            var now = clock.GetUtcNow().UtcDateTime;
            database.Add(new Rawnaq.Domain.Billing.CreditWallet(account.Id));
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
            await QueueDeliveryAsync(user, outbox, confirmationPage, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (DatabaseProvider.IsDuplicateKey(exception) &&
            exception.Entries.Any(entry => entry.Entity is RawnaqUser))
        {
            return RegistrationOutcome.Accepted;
        }
        finally
        {
            database.ChangeTracker.Clear();
        }

        return RegistrationOutcome.Accepted;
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
            await QueueDeliveryAsync(user, outbox, confirmationPage, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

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

    private async Task QueueDeliveryAsync(RawnaqUser user, VerificationOutbox outbox, Uri page, CancellationToken cancellationToken)
    {
        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        // Fragments stay client-side until submitted in the antiforgery-protected confirmation form.
        var link = new UriBuilder(page)
        {
            Fragment = user.Id.ToString(CultureInfo.InvariantCulture) + "." +
                WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token))
        }.Uri;
        database.AccountEmailDeliveries.Add(AccountEmailDispatcher.Create(protection, clock.GetUtcNow().UtcDateTime,
            new VerificationEmail(user.Email!, user.Locale, link, VerificationRequestId: outbox.Id)));
        await database.SaveChangesAsync(cancellationToken);
    }
}
