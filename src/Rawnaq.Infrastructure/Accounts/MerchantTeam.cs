using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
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

    public async Task<IReadOnlyList<MerchantScope>> ScopesAsync(CancellationToken cancellationToken)
    {
        var now = Now;
        if (await ReadIdentityAsync(cancellationToken) is not { } id ||
            await database.IsIdentityDeletionHeldAsync(id, now, cancellationToken))
            return [];

        var scopes = await (from membership in database.ActiveMerchantMemberships(id).AsNoTracking()
                            join account in database.Accounts on membership.AccountId equals account.Id
                            orderby account.DisplayName, account.Id
                            select new { account.Id, membership.Role, account.DisplayName,
                                Members = database.MerchantMemberships.Count(m => m.AccountId == account.Id &&
                                    m.IsActive && m.Status == MerchantMembershipStatus.Active) }).ToListAsync(cancellationToken);
        if (scopes.Count == 0)
            return [];

        var targets = scopes.Select(item => AccountSettings.TenantTarget(item.Id)).ToArray();
        var held = await database.AccountDeletionRequests.Where(item => targets.Contains(item.Target) && item.ExecuteAfterUtc <= now)
            .Select(item => item.Target).ToListAsync(cancellationToken);
        var heldTargets = held.ToHashSet(StringComparer.Ordinal);
        var balanceScopes = scopes.Where(item => MerchantPermissions.Allows(item.Role, MerchantPermission.ViewBalance, false, false) &&
            !heldTargets.Contains(AccountSettings.TenantTarget(item.Id))).Select(item => item.Id).ToArray();
        var balances = await Rawnaq.Infrastructure.Billing.WorkspaceBalances.ReadAsync(database, balanceScopes, cancellationToken);
        return scopes.Select(item => new MerchantScope(item.Id, item.Role, item.DisplayName,
            MerchantPermissions.Allows(item.Role, MerchantPermission.ViewTeam, false, false) &&
            !heldTargets.Contains(AccountSettings.TenantTarget(item.Id)),
            MerchantPermissions.Allows(item.Role, MerchantPermission.ViewTeam, false, false) &&
            !heldTargets.Contains(AccountSettings.TenantTarget(item.Id)) ? item.Members : null,
            balances.TryGetValue(item.Id, out var balance) ? balance : null)).ToList();
    }

    private IQueryable<MerchantInvitation> Received(long identityId, DateTime now) =>
        database.MerchantInvitations.Where(invite => invite.ClosedAtUtc == null && invite.ExpiresAtUtc > now &&
            database.Users.Any(user => user.Id == identityId && user.EmailConfirmed && user.IsActive &&
                user.NormalizedEmail == invite.NormalizedAddress));

    public async Task<IReadOnlyList<ReceivedInvitation>> ReceivedInvitationsAsync(CancellationToken cancellationToken)
    {
        if (await ReadIdentityAsync(cancellationToken) is not { } id ||
            await database.IsIdentityDeletionHeldAsync(id, Now, cancellationToken)) return [];
        var invitations = await (from invite in Received(id, Now)
                      join account in database.Accounts on invite.AccountId equals account.Id
                      where account.IsActive
                      orderby invite.ExpiresAtUtc
                      select new { invite.Id, invite.AccountId, account.DisplayName, invite.Role }).ToListAsync(cancellationToken);
        if (invitations.Count == 0) return [];
        var targets = invitations.Select(i => AccountSettings.TenantTarget(i.AccountId)).Distinct().ToArray();
        var closed = (await database.AccountDeletionRequests.Where(r => targets.Contains(r.Target))
            .Select(r => r.Target).ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        return invitations.Where(i => !closed.Contains(AccountSettings.TenantTarget(i.AccountId)))
            .Select(i => new ReceivedInvitation(i.Id, i.DisplayName, i.Role)).ToList();
    }

    public async Task<MerchantTeamResult> DeclineAsync(long invitationId, CancellationToken cancellationToken)
    {
        if (await ReadIdentityAsync(cancellationToken) is not { } id) return MerchantTeamResult.Forbidden;
        var accountId = await Received(id, Now).Where(i => i.Id == invitationId)
            .Select(i => (long?)i.AccountId).SingleOrDefaultAsync(cancellationToken);
        if (accountId is null) return MerchantTeamResult.Invalid;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await LockAccountAsync(accountId.Value, cancellationToken);
        if (await ReadIdentityAsync(cancellationToken) != id || await database.IsIdentityDeletionHeldAsync(id, Now, cancellationToken))
            return MerchantTeamResult.Forbidden;
        var invitation = await Received(id, Now).SingleOrDefaultAsync(i => i.AccountId == accountId && i.Id == invitationId, cancellationToken);
        if (invitation is null) return MerchantTeamResult.Invalid;
        invitation.ClosedAtUtc = Now;
        await RemoveDeliveryAsync(invitation.Id, cancellationToken);
        AddAudit(accountId.Value, id, null, invitation.Id, "Declined");
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return MerchantTeamResult.Success;
    }

    public async Task<bool> AllowsAsync(long accountId, MerchantPermission permission, CancellationToken cancellationToken)
    {
        var now = Now;
        if (await ReadActorAsync(accountId, cancellationToken) is not { } actor ||
            await database.IsIdentityDeletionHeldAsync(actor.UserId, now, cancellationToken) ||
            await database.IsTenantDeletionHeldAsync(accountId, now, cancellationToken) ||
            !MerchantPermissions.Allows(actor.Role, permission, actor.Purchase, actor.Consume))
            return false;
        return permission != MerchantPermission.Consume ||
            !await database.IsTenantDeletionOpenAsync(accountId, cancellationToken);
    }

    public async Task<MerchantTeamView?> ReadAsync(long accountId, CancellationToken cancellationToken)
    {
        var now = Now;
        if (await ReadActorAsync(accountId, cancellationToken) is not { } actor ||
            await database.IsIdentityDeletionHeldAsync(actor.UserId, now, cancellationToken) ||
            await database.IsTenantDeletionHeldAsync(accountId, now, cancellationToken) ||
            !MerchantPermissions.Allows(actor.Role, MerchantPermission.ViewTeam, actor.Purchase, actor.Consume))
            return null;

        var members = await (from membership in database.MerchantMemberships.AsNoTracking()
                             join user in database.Users on membership.UserId equals user.Id
                             where membership.AccountId == accountId && membership.IsActive &&
                                 membership.Status == MerchantMembershipStatus.Active
                             orderby membership.Role, membership.UserId
                             select new MerchantTeamMember(user.Id, user.DisplayName, membership.Role,
                                 membership.Purchase, membership.Consume)).ToListAsync(cancellationToken);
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
        if (address.Length > 256 || IdentityAttemptThrottle.HasControlCharacters(address) ||
            !new EmailAddressAttribute().IsValid(address))
            return MerchantTeamResult.Invalid;

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await LockAccountAsync(accountId, cancellationToken);
        var now = Now;
        if (await ReadActorAsync(accountId, cancellationToken) is not { } actor ||
            await database.IsIdentityDeletionHeldAsync(actor.UserId, now, cancellationToken) ||
            await database.IsTenantDeletionOpenAsync(accountId, cancellationToken) ||
            !MerchantPermissions.CanManage(actor.Role, role))
            return MerchantTeamResult.Forbidden;

        var normalized = users.NormalizeEmail(address);
        if (await database.MerchantMemberships.AnyAsync(m => m.AccountId == accountId && m.IsActive &&
            m.Status == MerchantMembershipStatus.Active && database.Users.Any(u => u.Id == m.UserId && u.NormalizedEmail == normalized), cancellationToken))
            return MerchantTeamResult.AlreadyMember;
        if (await database.MerchantInvitations.AnyAsync(item => item.AccountId == accountId &&
            item.NormalizedAddress == normalized && item.ClosedAtUtc == null && item.ExpiresAtUtc > now, cancellationToken))
            return MerchantTeamResult.PendingInvitation;
        if (await database.MerchantInvitations.AnyAsync(item => item.AccountId == accountId &&
            item.NormalizedAddress == normalized && item.SentAtUtc > now.AddMinutes(-1), cancellationToken))
            return MerchantTeamResult.Cooldown;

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
        var now = Now;
        var actor = await ReadActorAsync(accountId, cancellationToken);
        var invitation = await database.MerchantInvitations.SingleOrDefaultAsync(item => item.Id == invitationId &&
            item.AccountId == accountId && item.ClosedAtUtc == null, cancellationToken);
        if (actor is null || invitation is null ||
            await database.IsIdentityDeletionHeldAsync(actor.UserId, now, cancellationToken) ||
            (!cancel && await database.IsTenantDeletionOpenAsync(accountId, cancellationToken)) ||
            (cancel && await database.IsTenantDeletionHeldAsync(accountId, now, cancellationToken)) ||
            !MerchantPermissions.CanManage(actor.Role, invitation.Role))
            return MerchantTeamResult.Forbidden;

        if (!cancel && invitation.SentAtUtc > now.AddMinutes(-1))
            return MerchantTeamResult.Cooldown;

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
        var now = Now;
        var actor = await ReadActorAsync(accountId, cancellationToken);
        var target = await database.MerchantMemberships.SingleOrDefaultAsync(item => item.AccountId == accountId &&
            item.UserId == memberId && item.IsActive && item.Status == MerchantMembershipStatus.Active, cancellationToken);
        if (actor is null || target is null || actor.UserId == memberId ||
            await database.IsIdentityDeletionHeldAsync(actor.UserId, now, cancellationToken) ||
            (!remove && await database.IsTenantDeletionOpenAsync(accountId, cancellationToken)) ||
            (remove && await database.IsTenantDeletionHeldAsync(accountId, now, cancellationToken)) ||
            !MerchantPermissions.CanManage(actor.Role, target.Role) ||
            (!remove && !MerchantPermissions.CanManage(actor.Role, role)))
            return MerchantTeamResult.Forbidden;

        var targetUser = await users.FindByIdAsync(memberId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (targetUser is not { Kind: UserKind.Merchant })
            return MerchantTeamResult.Forbidden;

        if (remove)
        {
            target.Status = MerchantMembershipStatus.Removed;
            target.IsActive = false;
        }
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
        await database.AccountSessions.Where(item => item.UserId == memberId && item.RevokedAtUtc == null)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.RevokedAtUtc, now), cancellationToken);
        AddAudit(accountId, actor.UserId, memberId, null, remove ? "Removed" : "Changed");
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return MerchantTeamResult.Success;
    }

    public async Task<MerchantTeamResult> AcceptAsync(string token, MerchantInviteRegistration? registration,
        CancellationToken cancellationToken, long? expectedInvitationId = null)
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
            if (await database.IsTenantDeletionOpenAsync(accountId.Value, cancellationToken))
                return MerchantTeamResult.Invalid;
            var invitation = await database.MerchantInvitations.SingleOrDefaultAsync(item => item.AccountId == accountId &&
                item.Digest == digest && item.ClosedAtUtc == null && item.ExpiresAtUtc > now, cancellationToken);
            if (invitation is null || expectedInvitationId.HasValue && invitation.Id != expectedInvitationId)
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
                    IdentityAttemptThrottle.HasControlCharacters(registration.Name) ||
                    registration.Password.Length is < 12 or > 1024 ||
                    IdentityAttemptThrottle.HasControlCharacters(registration.Password))
                    return MerchantTeamResult.Invalid;
                user = new RawnaqUser { Kind = UserKind.Merchant, Email = invitation.Address,
                    UserName = invitation.Address, DisplayName = registration.Name.Trim(), Locale = registration.Locale,
                    EmailConfirmed = true };
                if (!(await users.CreateAsync(user, registration.Password)).Succeeded)
                    return MerchantTeamResult.Invalid;
                database.RegistrationConsents.Add(new RegistrationConsent { UserId = user.Id,
                    TermsVersion = registration.TermsVersion, PrivacyVersion = registration.PrivacyVersion, AcceptedAtUtc = now });
            }
            else if (user is not { Kind: UserKind.Merchant, IsActive: true, EmailConfirmed: true } ||
                await ReadIdentityAsync(cancellationToken) != user.Id ||
                await database.IsIdentityDeletionHeldAsync(user.Id, now, cancellationToken))
                return MerchantTeamResult.Invalid;

            var existing = await database.MerchantMemberships.FindAsync([accountId.Value, user.Id], cancellationToken);
            if (existing is { IsActive: true, Status: MerchantMembershipStatus.Active })
                return MerchantTeamResult.Invalid;
            if (existing is null)
                database.MerchantMemberships.Add(new MerchantMembership { UserId = user.Id, AccountId = accountId.Value,
                    Role = invitation.Role, Status = MerchantMembershipStatus.Active, IsActive = true, JoinedAtUtc = now });
            else
            {
                existing.Role = invitation.Role;
                existing.Status = MerchantMembershipStatus.Active;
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
        catch (DbUpdateException error) when (DatabaseProvider.IsDuplicateKey(error))
        {
            return MerchantTeamResult.Invalid;
        }
    }

    internal async Task<long?> ReadIdentityAsync(CancellationToken cancellationToken)
    {
        var request = context.HttpContext;
        if (request?.RequestServices is null || ActorId is not { } id ||
            request.User.FindFirstValue(users.Options.ClaimsIdentity.SecurityStampClaimType) is not { } stamp)
            return null;

        var ticket = await request.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        var now = Now;
        if (!ticket.Succeeded || users.GetUserId(ticket.Principal) != users.GetUserId(request.User) ||
            IdentitySessionEvents.SecretHash(ticket.Properties) is not { } hash ||
            !await database.AccountSessions.AsNoTracking().AnyAsync(session =>
                session.UserId == id && session.SecretHash == hash &&
                session.RevokedAtUtc == null && session.ExpiresAtUtc > now, cancellationToken))
            return null;

        var user = await database.Users.AsNoTracking()
            .Where(candidate => candidate.Id == id && candidate.Kind == UserKind.Merchant &&
                candidate.IsActive && candidate.EmailConfirmed)
            .Select(candidate => candidate.SecurityStamp)
            .SingleOrDefaultAsync(cancellationToken);
        return user is not null && string.Equals(user, stamp, StringComparison.Ordinal) ? id : null;
    }

    private async Task<MerchantMembership?> ReadActorAsync(long accountId, CancellationToken cancellationToken) =>
        await ReadIdentityAsync(cancellationToken) is { } id
            ? await database.ActiveMerchantMemberships(id).AsNoTracking()
                .SingleOrDefaultAsync(item => item.AccountId == accountId, cancellationToken)
            : null;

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
