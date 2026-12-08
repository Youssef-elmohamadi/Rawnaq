using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MySql.Data.MySqlClient;
using Rawnaq.Application.Accounts;
using Rawnaq.Domain.Accounts;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure.Accounts;

internal sealed class MerchantTeam(RawnaqDbContext database, UserManager<RawnaqUser> users,
    IHttpContextAccessor context, IDataProtectionProvider protection, TimeProvider clock) : IMerchantTeam
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private long? ActorId => context.HttpContext?.User is { } principal &&
        principal.HasClaim(IdentityAccess.MerchantClaim, "true") &&
        long.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public async Task<IReadOnlyList<MerchantScope>> ScopesAsync(CancellationToken cancellationToken) =>
        ActorId is { } id ? await database.ActiveMerchantMemberships(id).AsNoTracking().OrderBy(item => item.AccountId)
            .Select(item => new MerchantScope(item.AccountId, item.Role)).ToListAsync(cancellationToken) : [];

    public async Task<bool> AllowsAsync(long accountId, MerchantPermission permission, CancellationToken cancellationToken)
    {
        if (await ReadActorAsync(accountId, cancellationToken) is not { } actor ||
            !MerchantPermissions.Allows(actor.Role, permission, actor.Purchase, actor.Consume))
            return false;
        var target = AccountSettings.TenantTarget(accountId);
        return permission != MerchantPermission.Consume ||
            !await database.AccountDeletionRequests.AnyAsync(row => row.Target == target, cancellationToken);
    }

    public async Task<MerchantTeamView?> ReadAsync(long accountId, CancellationToken cancellationToken)
    {
        if (await ReadActorAsync(accountId, cancellationToken) is not { } actor ||
            !MerchantPermissions.Allows(actor.Role, MerchantPermission.ViewTeam, actor.Purchase, actor.Consume))
            return null;

        var members = await (from membership in database.MerchantMemberships.AsNoTracking()
                             join user in database.Users on membership.UserId equals user.Id
                             where membership.AccountId == accountId && membership.IsActive
                             orderby membership.Role, membership.UserId
                             select new MerchantTeamMember(user.Id, user.DisplayName, membership.Role,
                                 membership.Purchase, membership.Consume)).ToListAsync(cancellationToken);
        var now = Now;
        var invitations = await database.MerchantInvitations.AsNoTracking()
            .Where(item => item.AccountId == accountId && item.ClosedAtUtc == null && item.ExpiresAtUtc > now)
            .OrderByDescending(item => item.SentAtUtc).Select(item => new MerchantTeamInvite(item.Id, item.Address,
                item.Role, item.ExpiresAtUtc)).ToListAsync(cancellationToken);
        var events = actor.Role == MerchantRole.Owner
            ? await database.MerchantTeamAudit.AsNoTracking().Where(item => item.AccountId == accountId)
                .OrderByDescending(item => item.AtUtc).ThenByDescending(item => item.Id).Take(50)
                .Select(item => new MerchantTeamEvent(item.ActorId, item.TargetId, item.Action, item.AtUtc)).ToListAsync(cancellationToken)
            : [];
        return new MerchantTeamView(actor.Role, members, invitations, events);
    }

    public async Task<MerchantTeamResult> InviteAsync(long accountId, string address, MerchantRole role, Uri landing,
        string locale, CancellationToken cancellationToken)
    {
        address = address.Trim();
        if (address.Length > 256 || !new EmailAddressAttribute().IsValid(address))
            return MerchantTeamResult.Invalid;

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await LockAccountAsync(accountId, cancellationToken);
        if (await ReadActorAsync(accountId, cancellationToken) is not { } actor ||
            !MerchantPermissions.CanManage(actor.Role, role))
            return MerchantTeamResult.Forbidden;

        var normalized = users.NormalizeEmail(address);
        var now = Now;
        if (await database.MerchantInvitations.AnyAsync(item => item.AccountId == accountId &&
            item.NormalizedAddress == normalized && item.ClosedAtUtc == null && item.ExpiresAtUtc > now, cancellationToken))
            return MerchantTeamResult.Invalid;
        if (await database.MerchantInvitations.AnyAsync(item => item.AccountId == accountId &&
            item.NormalizedAddress == normalized && item.SentAtUtc > now.AddMinutes(-1), cancellationToken))
            return MerchantTeamResult.Invalid;

        var token = NewToken();
        var invitation = new MerchantInvitation { AccountId = accountId, IssuerId = actor.UserId, Address = address,
            NormalizedAddress = normalized, Role = role, Digest = Hash(token), SentAtUtc = now, ExpiresAtUtc = now.AddHours(48) };
        database.MerchantInvitations.Add(invitation);
        await database.SaveChangesAsync(cancellationToken);
        await QueueDeliveryAsync(invitation, token, landing, locale, cancellationToken);
        AddAudit(accountId, actor.UserId, null, invitation.Id, "Invited");
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return MerchantTeamResult.Success;
    }

    public async Task<MerchantTeamResult> ChangeInvitationAsync(long accountId, long invitationId, bool cancel, Uri? landing,
        string locale, CancellationToken cancellationToken)
    {
        if (!cancel && landing is null)
            return MerchantTeamResult.Invalid;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await LockAccountAsync(accountId, cancellationToken);
        var actor = await ReadActorAsync(accountId, cancellationToken);
        var invitation = await database.MerchantInvitations.SingleOrDefaultAsync(item => item.Id == invitationId &&
            item.AccountId == accountId && item.ClosedAtUtc == null, cancellationToken);
        if (actor is null || invitation is null || !MerchantPermissions.CanManage(actor.Role, invitation.Role))
            return MerchantTeamResult.Forbidden;

        var now = Now;
        if (!cancel && invitation.SentAtUtc > now.AddMinutes(-1))
            return MerchantTeamResult.Invalid;

        if (cancel)
        {
            invitation.ClosedAtUtc = now;
            await RemoveDeliveryAsync(invitation.Id, cancellationToken);
        }
        else
        {
            var token = NewToken();
            invitation.Digest = Hash(token);
            invitation.IssuerId = actor.UserId;
            invitation.SentAtUtc = now;
            invitation.ExpiresAtUtc = now.AddHours(48);
            await QueueDeliveryAsync(invitation, token, landing!, locale, cancellationToken);
        }
        AddAudit(accountId, actor.UserId, null, invitation.Id, cancel ? "Cancelled" : "Resent");
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return MerchantTeamResult.Success;
    }

    public async Task<MerchantTeamResult> ChangeMemberAsync(long accountId, long memberId, MerchantRole role, bool remove,
        bool purchase, bool consume, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await LockAccountAsync(accountId, cancellationToken);
        var actor = await ReadActorAsync(accountId, cancellationToken);
        var target = await database.MerchantMemberships.SingleOrDefaultAsync(item => item.AccountId == accountId &&
            item.UserId == memberId && item.IsActive, cancellationToken);
        if (actor is null || target is null || actor.UserId == memberId || !MerchantPermissions.CanManage(actor.Role, target.Role) ||
            (!remove && !MerchantPermissions.CanManage(actor.Role, role)))
            return MerchantTeamResult.Forbidden;

        var targetUser = await users.FindByIdAsync(memberId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (targetUser is not { Kind: UserKind.Merchant })
            return MerchantTeamResult.Forbidden;

        if (remove)
            target.IsActive = false;
        else
        {
            if (actor.Role != MerchantRole.Owner && (purchase || consume || (target.Role == role && (target.Purchase || target.Consume))))
                return MerchantTeamResult.Forbidden;
            if ((purchase && role != MerchantRole.Manager) || (consume && role != MerchantRole.Editor))
                return MerchantTeamResult.Invalid;
            target.Role = role;
            target.Purchase = purchase;
            target.Consume = consume;
        }

        target.Version++;
        if (!(await users.UpdateSecurityStampAsync(targetUser)).Succeeded)
            return MerchantTeamResult.Invalid;
        var now = Now;
        await database.AccountSessions.Where(item => item.UserId == memberId && item.RevokedAtUtc == null)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.RevokedAtUtc, now), cancellationToken);
        AddAudit(accountId, actor.UserId, memberId, null, remove ? "Removed" : "Changed");
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return MerchantTeamResult.Success;
    }

    public async Task<MerchantTeamResult> AcceptAsync(string token, MerchantInviteRegistration? registration,
        CancellationToken cancellationToken)
    {
        if (token.Length != 64 || !token.All(Uri.IsHexDigit))
            return MerchantTeamResult.Invalid;
        var digest = Hash(token);
        var accountId = await database.MerchantInvitations.AsNoTracking().Where(item => item.Digest == digest)
            .Select(item => (long?)item.AccountId).SingleOrDefaultAsync(cancellationToken);
        if (accountId is null)
            return MerchantTeamResult.Invalid;

        try
        {
            await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
            await LockAccountAsync(accountId.Value, cancellationToken);
            var now = Now;
            var invitation = await database.MerchantInvitations.SingleOrDefaultAsync(item => item.AccountId == accountId &&
                item.Digest == digest && item.ClosedAtUtc == null && item.ExpiresAtUtc > now, cancellationToken);
            if (invitation is null)
                return MerchantTeamResult.Invalid;
            var issuer = await database.ActiveMerchantMemberships(invitation.IssuerId).AsNoTracking()
                .SingleOrDefaultAsync(item => item.AccountId == accountId, cancellationToken);
            if (issuer is null || !MerchantPermissions.CanManage(issuer.Role, invitation.Role) ||
                !await database.Users.AnyAsync(user => user.Id == invitation.IssuerId && user.IsActive &&
                    user.Kind == UserKind.Merchant && user.EmailConfirmed, cancellationToken))
                return MerchantTeamResult.Invalid;

            var user = await database.Users.SingleOrDefaultAsync(item => item.NormalizedEmail == invitation.NormalizedAddress, cancellationToken);
            if (user is null)
            {
                if (ActorId is not null || context.HttpContext?.User.Identity?.IsAuthenticated == true || registration is null ||
                    string.IsNullOrWhiteSpace(registration.Name) || registration.Name.Length > 160 ||
                    registration.Password.Length is < 12 or > 1024)
                    return MerchantTeamResult.Invalid;
                user = new RawnaqUser { Kind = UserKind.Merchant, Email = invitation.Address,
                    UserName = invitation.Address, DisplayName = registration.Name.Trim(), Locale = registration.Locale,
                    EmailConfirmed = true };
                if (!(await users.CreateAsync(user, registration.Password)).Succeeded)
                    return MerchantTeamResult.Invalid;
                database.RegistrationConsents.Add(new RegistrationConsent { UserId = user.Id,
                    TermsVersion = registration.TermsVersion, PrivacyVersion = registration.PrivacyVersion, AcceptedAtUtc = now });
            }
            else if (user is not { Kind: UserKind.Merchant, IsActive: true, EmailConfirmed: true } || ActorId != user.Id)
                return MerchantTeamResult.Invalid;

            var existing = await database.MerchantMemberships.FindAsync([accountId.Value, user.Id], cancellationToken);
            if (existing?.IsActive == true)
                return MerchantTeamResult.Invalid;
            if (existing is null)
                database.MerchantMemberships.Add(new MerchantMembership { UserId = user.Id, AccountId = accountId.Value,
                    Role = invitation.Role, JoinedAtUtc = now });
            else
            {
                existing.Role = invitation.Role;
                existing.IsActive = true;
                existing.Consume = false;
                existing.Purchase = false;
                existing.Version++;
            }
            invitation.ClosedAtUtc = now;
            await RemoveDeliveryAsync(invitation.Id, cancellationToken);
            AddAudit(accountId.Value, user.Id, user.Id, invitation.Id, "Accepted");
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return MerchantTeamResult.Success;
        }
        catch (DbUpdateException error) when (error.GetBaseException() is MySqlException { Number: 1062 })
        {
            return MerchantTeamResult.Invalid;
        }
    }

    private async Task<MerchantMembership?> ReadActorAsync(long accountId, CancellationToken cancellationToken)
    {
        if (ActorId is not { } id || context.HttpContext?.User.FindFirstValue(users.Options.ClaimsIdentity.SecurityStampClaimType) is not { } stamp)
            return null;

        return await database.ActiveMerchantMemberships(id).AsNoTracking().SingleOrDefaultAsync(item =>
            item.AccountId == accountId && database.Users.Any(user => user.Id == id && user.Kind == UserKind.Merchant &&
                user.IsActive && user.EmailConfirmed && user.SecurityStamp == stamp), cancellationToken);
    }

    private async Task LockAccountAsync(long accountId, CancellationToken cancellationToken) =>
        _ = await database.Database.ExecuteSqlInterpolatedAsync($"SELECT Id FROM Accounts WHERE Id = {accountId} FOR UPDATE", cancellationToken);

    private void AddAudit(long accountId, long actor, long? target, long? invitationId, string action) =>
        database.MerchantTeamAudit.Add(new MerchantTeamAudit { AccountId = accountId, ActorId = actor,
            TargetId = target, InvitationId = invitationId, Action = action, AtUtc = Now });

    private async Task QueueDeliveryAsync(MerchantInvitation invitation, string token, Uri landing, string locale,
        CancellationToken cancellationToken)
    {
        var link = new UriBuilder(landing) { Fragment = token }.Uri;
        var protectedLink = protection.CreateProtector(MerchantInvitationDispatcher.Purpose).Protect(link.AbsoluteUri);
        await RemoveDeliveryAsync(invitation.Id, cancellationToken);
        database.MerchantInvitationDeliveries.Add(new MerchantInvitationDelivery { InvitationId = invitation.Id,
            Digest = invitation.Digest, Locale = locale, ProtectedLink = protectedLink, AvailableAtUtc = Now });
    }

    private Task<int> RemoveDeliveryAsync(long invitationId, CancellationToken cancellationToken) =>
        database.MerchantInvitationDeliveries.Where(item => item.InvitationId == invitationId).ExecuteDeleteAsync(cancellationToken);

    private static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token)));
}
