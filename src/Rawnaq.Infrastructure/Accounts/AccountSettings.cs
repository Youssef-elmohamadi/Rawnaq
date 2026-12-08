using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MySql.Data.MySqlClient;
using Rawnaq.Application.Accounts;
using Rawnaq.Domain.Accounts;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure.Accounts;

internal sealed class AccountSettings(RawnaqDbContext database, UserManager<RawnaqUser> users,
    IHttpContextAccessor accessor, TwoFactorProofs proofs, PlatformStaffAccess platform,
    IEmailService mail, IDataProtectionProvider protection, TimeProvider clock) : IAccountSettings
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private HttpContext Context => accessor.HttpContext!;

    internal static string IdentityTarget(long id) => "Identity:" + id.ToString(CultureInfo.InvariantCulture);
    internal static string TenantTarget(long id) => "Tenant:" + id.ToString(CultureInfo.InvariantCulture);

    public async Task<PersonalSettings?> ReadAsync(CancellationToken cancellationToken)
    {
        var user = await ReadActorAsync(cancellationToken);
        if (user is null)
            return null;
        var saved = await database.UserNotificationPreferences.Where(row => row.UserId == user.Id)
            .ToDictionaryAsync(row => (row.Event, row.Channel), row => row.Enabled, cancellationToken);
        var choices = from channel in Enum.GetValues<NotificationChannel>()
                      from notification in Enum.GetValues<OptionalNotification>()
                      select new NotificationPreference(notification, channel, saved.GetValueOrDefault((notification, channel), true));
        return new PersonalSettings(user.Email!, user.TwoFactorEnabled,
            new(user.DisplayName, user.Locale, user.Theme, choices.ToArray()),
            await ReadDeletionAsync(IdentityTarget(user.Id), cancellationToken));
    }

    public async Task<bool> SaveAsync(AccountPreferences preferences, CancellationToken cancellationToken)
    {
        var name = preferences.Name.Trim();
        if (name.Length is < 1 or > 160 || preferences.Locale is not ("ar" or "en") || !ValidTheme(preferences.Theme) ||
            preferences.Notifications.Any(choice => !Enum.IsDefined(choice.Event) || !Enum.IsDefined(choice.Channel)) ||
            preferences.Notifications.Select(choice => (choice.Event, choice.Channel)).Distinct().Count() != preferences.Notifications.Count)
            return false;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await ReadActorAsync(cancellationToken) is not { } user)
            return false;
        user.DisplayName = name;
        user.Locale = preferences.Locale;
        user.Theme = preferences.Theme;
        var saved = await database.UserNotificationPreferences.Where(row => row.UserId == user.Id)
            .ToDictionaryAsync(row => (row.Event, row.Channel), cancellationToken);
        foreach (var choice in preferences.Notifications)
        {
            if (saved.TryGetValue((choice.Event, choice.Channel), out var current))
                current.Enabled = choice.Enabled;
            else
                database.UserNotificationPreferences.Add(new UserNotificationPreference { UserId = user.Id,
                    Event = choice.Event, Channel = choice.Channel, Enabled = choice.Enabled });
        }
        AddAudit(user.Id, user.Id, "ProfileUpdated");
        if (!(await users.UpdateAsync(user)).Succeeded)
            return false;
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<bool> SetThemeAsync(string theme, CancellationToken cancellationToken)
    {
        if (!ValidTheme(theme))
            return false;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await ReadActorAsync(cancellationToken) is not { } user)
            return false;
        user.Theme = theme;
        if (!(await users.UpdateAsync(user)).Succeeded)
            return false;
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<AccountSettingResult> RequestEmailAsync(string address, string password, string code, Uri landing,
        CancellationToken cancellationToken)
    {
        address = address.Trim();
        if (!mail.IsAvailable || address.Length > 256 || !new EmailAddressAttribute().IsValid(address))
            return AccountSettingResult.Invalid;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await ReadActorAsync(cancellationToken) is not { } user || !await VerifyAsync(user, password, code, cancellationToken))
            return AccountSettingResult.Forbidden;

        var now = Now;
        var normalized = users.NormalizeEmail(address);
        var request = await database.EmailChangeRequests.FindAsync([user.Id], cancellationToken);
        if (await database.Users.AnyAsync(row => row.NormalizedEmail == normalized, cancellationToken) ||
            request is not null && request.RequestedAtUtc > now.AddMinutes(-1))
            return AccountSettingResult.Conflict;
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        if (request is null)
        {
            request = new EmailChangeRequest { UserId = user.Id };
            database.EmailChangeRequests.Add(request);
        }
        request.Address = address;
        request.Digest = TwoFactorProofs.Digest(token);
        request.SecurityStamp = user.SecurityStamp!;
        request.RequestedAtUtc = now;
        request.ExpiresAtUtc = now.AddHours(24);
        var link = new UriBuilder(landing) { Fragment = token }.Uri;
        database.AccountEmailDeliveries.Add(AccountEmailDispatcher.Create(protection, now,
            new VerificationEmail(address, user.Locale, link, AccountEmailKind.EmailChange), request.Digest));
        AddAudit(user.Id, user.Id, "EmailChangeRequested");
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return AccountSettingResult.Success;
    }

    public async Task<AccountSettingResult> ConfirmEmailAsync(string token, CancellationToken cancellationToken)
    {
        if (token.Length != 64 || !token.All(char.IsAsciiHexDigit))
            return AccountSettingResult.Invalid;
        var digest = TwoFactorProofs.Digest(token);
        var id = await database.EmailChangeRequests.AsNoTracking().Where(row => row.Digest == digest)
            .Select(row => (long?)row.UserId).SingleOrDefaultAsync(cancellationToken);
        if (id is null)
            return AccountSettingResult.Invalid;
        try
        {
            await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
            await proofs.LockUserAsync(id.Value, cancellationToken);
            var request = await database.EmailChangeRequests.SingleOrDefaultAsync(row =>
                row.UserId == id && row.Digest == digest && row.ExpiresAtUtc > Now, cancellationToken);
            var user = await database.Users.SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (request is null || user is not { IsActive: true, EmailConfirmed: true } ||
                request.SecurityStamp != user.SecurityStamp || await users.IsLockedOutAsync(user))
                return AccountSettingResult.Invalid;
            database.AccountEmailDeliveries.Add(AccountEmailDispatcher.Create(protection, Now,
                new VerificationEmail(user.Email!, user.Locale, null, AccountEmailKind.EmailChanged)));
            user.Email = request.Address;
            user.UserName = request.Address;
            database.EmailChangeRequests.Remove(request);
            AddAudit(user.Id, user.Id, "EmailChanged");
            if (!(await users.UpdateSecurityStampAsync(user)).Succeeded)
                return AccountSettingResult.Conflict;
            var now = Now;
            await database.RecoveryRequests.Where(row => row.UserId == id && row.ClosedAtUtc == null)
                .ExecuteUpdateAsync(update => update.SetProperty(row => row.ClosedAtUtc, now), cancellationToken);
            await RevokeSessionsAsync(user.Id, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException error) when (error.InnerException is MySqlException { Number: 1062 })
        {
            return AccountSettingResult.Conflict;
        }
        return AccountSettingResult.Success;
    }

    public async Task<TenantSettings?> ReadTenantAsync(long accountId, CancellationToken cancellationToken)
    {
        if (await ReadActorAsync(cancellationToken) is not { Kind: UserKind.Merchant } user ||
            await MembershipAsync(user.Id, accountId, cancellationToken) is not { } membership)
            return null;
        var name = await database.Accounts.Where(row => row.Id == accountId).Select(row => row.DisplayName)
            .SingleAsync(cancellationToken);
        return new TenantSettings(name, membership.Role == MerchantRole.Owner, user.TwoFactorEnabled,
            await ReadDeletionAsync(TenantTarget(accountId), cancellationToken));
    }

    public async Task<AccountSettingResult> RenameTenantAsync(long accountId, string name, CancellationToken cancellationToken)
    {
        name = name.Trim();
        if (name.Length is < 1 or > 160)
            return AccountSettingResult.Invalid;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await LockAccountAsync(accountId, cancellationToken);
        if (await ReadActorAsync(cancellationToken) is not { Kind: UserKind.Merchant } user ||
            await MembershipAsync(user.Id, accountId, cancellationToken) is not { Role: MerchantRole.Owner })
            return AccountSettingResult.Forbidden;
        var account = await database.Accounts.SingleAsync(row => row.Id == accountId, cancellationToken);
        account.Rename(name);
        AddAudit(user.Id, accountId, "TenantRenamed");
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return AccountSettingResult.Success;
    }

    public async Task<AccountSettingResult> LeaveAsync(long accountId, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await LockAccountAsync(accountId, cancellationToken);
        if (await ReadActorAsync(cancellationToken) is not { Kind: UserKind.Merchant } user ||
            await MembershipAsync(user.Id, accountId, cancellationToken) is not { } membership ||
            membership.Role == MerchantRole.Owner)
            return AccountSettingResult.Forbidden;
        membership.IsActive = false;
        membership.Version++;
        database.MerchantTeamAudit.Add(new MerchantTeamAudit { AccountId = accountId, ActorId = user.Id,
            TargetId = user.Id, Action = "Left", AtUtc = Now });
        AddAudit(user.Id, accountId, "TenantLeft");
        if (!(await users.UpdateSecurityStampAsync(user)).Succeeded)
            return AccountSettingResult.Conflict;
        await RevokeSessionsAsync(user.Id, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await Context.SignOutAsync(IdentityConstants.ApplicationScheme);
        return AccountSettingResult.Success;
    }

    public async Task<AccountSettingResult> ChangeDeletionAsync(long? accountId, bool cancel, string password, string code,
        CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (accountId is { } tenant)
            await LockAccountAsync(tenant, cancellationToken);
        else if (Context.User.HasClaim(IdentityAccess.StaffMfaClaim, "true"))
            await platform.LockGuardAsync(cancellationToken);
        if (await ReadActorAsync(cancellationToken) is not { } user)
            return AccountSettingResult.Forbidden;
        if (accountId is { } account && (user.Kind != UserKind.Merchant ||
            await MembershipAsync(user.Id, account, cancellationToken) is not { Role: MerchantRole.Owner }))
            return AccountSettingResult.Forbidden;
        if (!cancel && accountId is null && !await CanRequestIdentityDeletionAsync(user, cancellationToken))
            return AccountSettingResult.Forbidden;
        if (!await VerifyAsync(user, password, code, cancellationToken))
            return AccountSettingResult.Forbidden;

        var target = accountId is { } scope ? TenantTarget(scope) : IdentityTarget(user.Id);
        var request = await database.AccountDeletionRequests.FindAsync([target], cancellationToken);
        var now = Now;
        if (cancel)
        {
            if (request is null || request.ExecuteAfterUtc <= now)
                return AccountSettingResult.Conflict;
            database.AccountDeletionRequests.Remove(request);
        }
        else
        {
            if (request is not null)
                return AccountSettingResult.Conflict;
            database.AccountDeletionRequests.Add(new AccountDeletionRequest { Target = target, RequestedBy = user.Id,
                RequestedAtUtc = now, ExecuteAfterUtc = now.AddDays(14) });
        }
        AddAudit(user.Id, accountId ?? user.Id, accountId is null
            ? cancel ? "IdentityDeletionCancelled" : "IdentityDeletionRequested"
            : cancel ? "TenantDeletionCancelled" : "TenantDeletionRequested");
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return AccountSettingResult.Success;
    }

    private async Task<bool> CanRequestIdentityDeletionAsync(RawnaqUser user, CancellationToken cancellationToken)
    {
        if (user.Kind == UserKind.Merchant)
            return !await database.MerchantMemberships.AnyAsync(row => row.UserId == user.Id && row.IsActive &&
                row.Role == MerchantRole.Owner, cancellationToken);
        return !await users.IsInRoleAsync(user, PlatformAccess.SuperAdmin) ||
            await platform.HasEligibleAdministratorAsync(cancellationToken, user.Id);
    }

    private async Task<RawnaqUser?> ReadActorAsync(CancellationToken cancellationToken)
    {
        var principal = Context.User;
        if ((!principal.HasClaim(IdentityAccess.MerchantClaim, "true") &&
             !principal.HasClaim(IdentityAccess.StaffMfaClaim, "true")) ||
            !long.TryParse(users.GetUserId(principal), out var id))
            return null;
        var write = database.Database.CurrentTransaction is not null;
        if (write)
            await proofs.LockUserAsync(id, cancellationToken);
        var identities = write ? database.Users.AsTracking() : database.Users.AsNoTracking();
        var user = await identities.SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        var stamp = principal.FindFirstValue(users.Options.ClaimsIdentity.SecurityStampClaimType);
        if (user is not { IsActive: true, EmailConfirmed: true } || stamp is null || stamp != user.SecurityStamp)
            return null;
        var ticket = await Context.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        var hash = IdentitySessionEvents.SecretHash(ticket.Properties);
        return hash is not null && await database.AccountSessions.AnyAsync(row => row.UserId == id && row.SecretHash == hash &&
            row.RevokedAtUtc == null && row.ExpiresAtUtc > Now, cancellationToken) ? user : null;
    }

    private async Task<bool> VerifyAsync(RawnaqUser user, string password, string code, CancellationToken cancellationToken) =>
        password.Length is > 0 and <= 1024 && !await users.IsLockedOutAsync(user) && await users.CheckPasswordAsync(user, password) &&
        (!user.TwoFactorEnabled || await proofs.ConsumeAuthenticatorAsync(user, code, cancellationToken));

    private Task<MerchantMembership?> MembershipAsync(long userId, long accountId, CancellationToken cancellationToken) =>
        database.ActiveMerchantMemberships(userId).SingleOrDefaultAsync(row => row.AccountId == accountId, cancellationToken);

    private async Task<DeletionView> ReadDeletionAsync(string target, CancellationToken cancellationToken)
    {
        var request = await database.AccountDeletionRequests.AsNoTracking().SingleOrDefaultAsync(row => row.Target == target, cancellationToken);
        return request is null ? DeletionView.None : new DeletionView(request.ExecuteAfterUtc > Now
            ? DeletionStatus.Scheduled : DeletionStatus.AwaitingPolicy, request.ExecuteAfterUtc);
    }

    private async Task LockAccountAsync(long id, CancellationToken cancellationToken) =>
        _ = await database.Database.ExecuteSqlInterpolatedAsync($"SELECT Id FROM Accounts WHERE Id={id} FOR UPDATE", cancellationToken);

    private Task<int> RevokeSessionsAsync(long userId, CancellationToken cancellationToken) =>
        database.AccountSessions.Where(row => row.UserId == userId && row.RevokedAtUtc == null)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.RevokedAtUtc, Now), cancellationToken);

    private void AddAudit(long actorId, long targetId, string action) =>
        database.AuditLog.Add(new PlatformAuditRecord { AtUtc = Now, ActorId = actorId, TargetId = targetId,
            Action = action, Reason = "AccountSettings", CorrelationId = Context.TraceIdentifier });

    private static bool ValidTheme(string theme) => theme is "light" or "dark" or "system";
}
