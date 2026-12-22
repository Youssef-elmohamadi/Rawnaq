using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Diagnostics;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Accounts;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure.Accounts;

internal sealed class PlatformStaffAccess(RawnaqDbContext database, UserManager<RawnaqUser> users,
    ProtectedIdentityStore userStore, IHttpContextAccessor accessor, TimeProvider clock, IEmailService email, TwoFactorProofs proofs,
    SensitiveVerificationGate gate)
    : IPlatformStaffAccess, IPlatformBootstrap
{
    private static readonly TimeSpan VerificationWindow = TimeSpan.FromMinutes(5);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private IQueryable<RawnaqUser> Staff => database.Users.Where(user => user.Kind == UserKind.Staff);

    public async Task<bool> AllowsAsync(string permission, CancellationToken cancellationToken)
    {
        var actor = await ReadActorAsync(cancellationToken);
        return actor is not null && await AllowsAsync(actor.Value.UserId, permission, cancellationToken);
    }

    public async Task<bool> IsRecentlyVerifiedAsync(CancellationToken cancellationToken)
    {
        var actor = await ReadActorAsync(cancellationToken);
        return actor is not null && await RecentlyVerifiedAsync(actor.Value, cancellationToken);
    }

    public Task<PlatformAccessResult> ReauthenticateAsync(string password, string code, CancellationToken cancellationToken) =>
        ReauthenticateAsync(password, code, [PlatformAccess.ManageStaff], cancellationToken);

    public Task<PlatformAccessResult> ReauthenticateFinanceAsync(string password, string code, CancellationToken cancellationToken) =>
        ReauthenticateAsync(password, code, [PlatformAccess.ApprovePayments, PlatformAccess.ReadEvidence,
            PlatformAccess.WritePackages, PlatformAccess.WriteRates, PlatformAccess.WriteChannels, PlatformAccess.AdjustCredits], cancellationToken);

    public Task<PlatformAccessResult> ReauthenticateAiAsync(string password, string code, CancellationToken cancellationToken) =>
        ReauthenticateAsync(password, code, [PlatformAccess.ManageAi], cancellationToken);

    private async Task<PlatformAccessResult> ReauthenticateAsync(string password, string code, string[] permissions,
        CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await LockGuardAsync(cancellationToken);
        var actor = await ReadActorAsync(cancellationToken);
        if (actor is null || await AuthorizedActorAsync(permissions, cancellationToken) != actor.Value.UserId)
            return PlatformAccessResult.Forbidden;
        await proofs.LockUserAsync(actor.Value.UserId, cancellationToken);
        var user = await database.Users.SingleOrDefaultAsync(row => row.Id == actor.Value.UserId, cancellationToken);
        if (user is null)
            return PlatformAccessResult.Forbidden;

        var verification = await gate.VerifyAuthenticatedAsync(user, password, code, requireMfaWhenEnabled: true,
            checkPassword: true, cancellationToken);
        if (verification != VerificationStatus.Succeeded)
        {
            await transaction.CommitAsync(cancellationToken);
            if (verification == VerificationStatus.SessionRevoked)
            {
                await gate.SignOutApplicationAsync();
                return PlatformAccessResult.Forbidden;
            }
            return PlatformAccessResult.Invalid;
        }

        var sessionId = await CurrentSession(actor.Value).Select(session => (Guid?)session.Id).SingleOrDefaultAsync(cancellationToken);
        if (sessionId is null)
            return PlatformAccessResult.Forbidden;
        var verificationRow = await database.PlatformSessionVerifications.FindAsync([sessionId.Value], cancellationToken);
        if (verificationRow is null)
            database.PlatformSessionVerifications.Add(new PlatformSessionVerification { SessionId = sessionId.Value, VerifiedAtUtc = Now });
        else
            verificationRow.VerifiedAtUtc = Now;
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return PlatformAccessResult.Success;
    }

    internal async Task<long?> AuthorizedActorAsync(string[] permissions, CancellationToken token, bool recent = false)
    {
        if (await ReadActorAsync(token) is not { } actor || recent && !await RecentlyVerifiedAsync(actor, token))
            return null;
        foreach (var permission in permissions)
            if (await AllowsAsync(actor.UserId, permission, token)) return actor.UserId;
        return null;
    }

    public async Task<IReadOnlyList<PlatformStaff>> ListStaffAsync(long after, CancellationToken cancellationToken)
    {
        if (!await AllowsAsync(PlatformAccess.ManageStaff, cancellationToken))
            return [];

        var page = await Staff.AsNoTracking().Where(user => user.Id > after).OrderBy(user => user.Id).Take(30)
            .Select(user => new { user.Id, user.DisplayName, user.IsActive, user.TwoFactorEnabled }).ToListAsync(cancellationToken);
        var ids = page.Select(user => user.Id).ToArray();
        var roles = await (from membership in database.UserRoles.AsNoTracking()
                           join role in database.Roles.AsNoTracking() on membership.RoleId equals role.Id
                           where ids.Contains(membership.UserId)
                           select new { membership.UserId, role.Name }).ToListAsync(cancellationToken);
        var overrides = await database.PlatformUserPermissions.AsNoTracking()
            .Where(rule => ids.Contains(rule.UserId)).ToListAsync(cancellationToken);
        return page.Select(user => new PlatformStaff(user.Id, user.DisplayName, user.IsActive, user.TwoFactorEnabled,
            roles.Where(role => role.UserId == user.Id).Select(role => role.Name!).Order().ToArray(),
            overrides.Where(rule => rule.UserId == user.Id).ToDictionary(rule => rule.Code, rule => rule.Allowed))).ToArray();
    }

    public async Task<string?> IssueAuthenticatorEnrollmentAsync(long targetId, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await LockGuardAsync(cancellationToken);
        await proofs.LockUserAsync(targetId, cancellationToken);
        var actor = await ReadActorAsync(cancellationToken);
        if (actor is null || actor.Value.UserId == targetId ||
            !await AllowsAsync(actor.Value.UserId, PlatformAccess.ManageStaff, cancellationToken) ||
            !await RecentlyVerifiedAsync(actor.Value, cancellationToken) ||
            !await Staff.AnyAsync(user => user.Id == targetId && user.IsActive && user.EmailConfirmed &&
                !user.TwoFactorEnabled, cancellationToken))
            return null;

        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var existing = await database.StaffAuthenticatorEnrollments.FindAsync([targetId], cancellationToken);
        if (existing is null)
            database.StaffAuthenticatorEnrollments.Add(new StaffAuthenticatorEnrollment { UserId = targetId,
                Digest = TwoFactorProofs.Digest(code), ExpiresAtUtc = Now.AddMinutes(30) });
        else
        {
            existing.Digest = TwoFactorProofs.Digest(code);
            existing.ExpiresAtUtc = Now.AddMinutes(30);
        }
        database.TwoFactorAudit.Add(new TwoFactorAudit { UserId = targetId, ActorId = actor.Value.UserId,
            Action = "StaffEnrollmentIssued", AtUtc = Now });
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return code;
    }

    public async Task<int> SealExistingAuthenticatorsAsync(CancellationToken cancellationToken)
    {
        var ids = await database.UserTokens.AsNoTracking()
            .Where(row => row.LoginProvider == "[AspNetUserStore]" && row.Name == "AuthenticatorKey" &&
                row.Value != null && !row.Value.StartsWith(ProtectedIdentityStore.Prefix))
            .Select(row => row.UserId).ToListAsync(cancellationToken);
        foreach (var id in ids)
        {
            await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
            await proofs.LockUserAsync(id, cancellationToken);
            var user = await database.Users.SingleAsync(row => row.Id == id, cancellationToken);
            await userStore.SealExistingAsync(user, cancellationToken);
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        return ids.Count;
    }

    public async Task<IReadOnlyList<PlatformAudit>> ListAuditAsync(CancellationToken cancellationToken)
    {
        if (!await AllowsAsync(PlatformAccess.ReadAudit, cancellationToken))
            return [];

        return await database.AuditLog.AsNoTracking().OrderByDescending(entry => entry.AtUtc)
            .ThenByDescending(entry => entry.Id).Take(100).Select(entry => new PlatformAudit(entry.AtUtc,
                entry.ActorId, entry.EntityType, entry.TargetId, entry.Action, entry.Before, entry.After, entry.Reason, entry.CorrelationId)
                { Id = entry.Id })
            .ToListAsync(cancellationToken);
    }

    public async Task<PlatformAccessResult> ChangeAsync(PlatformStaffChange change, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await LockGuardAsync(cancellationToken);
        var actor = await ReadActorAsync(cancellationToken);
        if (actor is null || actor.Value.UserId == change.TargetId ||
            !await AllowsAsync(actor.Value.UserId, PlatformAccess.ManageStaff, cancellationToken))
            return PlatformAccessResult.Forbidden;
        if (!await RecentlyVerifiedAsync(actor.Value, cancellationToken))
            return PlatformAccessResult.Reauthenticate;
        if (change.Reason is not ("RoleChange" or "AccessReview" or "Security"))
            return PlatformAccessResult.Invalid;

        var target = await Staff.SingleOrDefaultAsync(user => user.Id == change.TargetId, cancellationToken);
        if (target is null)
            return PlatformAccessResult.Invalid;

        var roleNames = await users.GetRolesAsync(target);
        var before = change.Value;
        var after = change.Value;
        IdentityResult? roleChange = null;
        switch (change.Action)
        {
            case "assign" when change.Value is { } role && PlatformAccess.Roles.Contains(role) && !roleNames.Contains(role):
                if (role == PlatformAccess.SuperAdmin && !await EligibleAdministratorAsync(target))
                    return PlatformAccessResult.Invalid;
                roleChange = await users.AddToRoleAsync(target, role);
                before = null;
                break;
            case "remove" when change.Value is { } role && PlatformAccess.Roles.Contains(role) && roleNames.Contains(role):
                roleChange = await users.RemoveFromRoleAsync(target, role);
                after = null;
                break;
            case "deny" or "allow" or "clear":
                var permission = PlatformAccess.Permissions.FirstOrDefault(value => value.Code == change.Value);
                if (permission is null || (change.Action == "allow" && !WithinRoleBoundary(permission, roleNames)))
                    return PlatformAccessResult.Invalid;
                var existing = await database.PlatformUserPermissions.FindAsync([target.Id, permission.Code], cancellationToken);
                var allow = change.Action == "allow";
                if (change.Action == "clear" ? existing is null : existing?.Allowed == allow)
                    return PlatformAccessResult.Invalid;
                before = existing is null ? null : PermissionValue(existing.Code, existing.Allowed);
                after = change.Action == "clear" ? null : PermissionValue(permission.Code, allow);
                if (change.Action == "clear")
                    database.PlatformUserPermissions.Remove(existing!);
                else if (existing is null)
                    database.PlatformUserPermissions.Add(new PlatformUserPermission { UserId = target.Id, Code = permission.Code, Allowed = allow });
                else
                    existing.Allowed = allow;
                break;
            case "suspend" when target.IsActive:
            case "reactivate" when !target.IsActive:
                before = target.IsActive ? "Active" : "Suspended";
                target.IsActive = !target.IsActive;
                after = target.IsActive ? "Active" : "Suspended";
                break;
            default:
                return PlatformAccessResult.Invalid;
        }

        if (roleChange is { Succeeded: false } || !(await users.UpdateSecurityStampAsync(target)).Succeeded)
            return PlatformAccessResult.Invalid;
        if (!await HasEligibleAdministratorAsync(cancellationToken))
            return PlatformAccessResult.LastSuperAdmin;

        AddAudit(actor.Value.UserId, target.Id, change.Action, before, after, change.Reason);
        var now = Now;
        await database.AccountSessions.Where(session => session.UserId == target.Id && session.RevokedAtUtc == null)
            .ExecuteUpdateAsync(update => update.SetProperty(session => session.RevokedAtUtc, now), cancellationToken);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return PlatformAccessResult.Success;
    }

    public async Task<PlatformAccessResult> PromoteAsync(string emailAddress, string password, string code, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var guard = await LockGuardAsync(cancellationToken);
        if (await IsInitializedAsync(guard, cancellationToken))
            return PlatformAccessResult.AlreadyInitialized;

        var normalized = users.NormalizeEmail(emailAddress.Trim());
        var user = await Staff.SingleOrDefaultAsync(candidate => candidate.NormalizedEmail == normalized, cancellationToken);
        if (user is null || !await EligibleAdministratorAsync(user) || await users.IsLockedOutAsync(user) ||
            !await CredentialsValidAsync(user, password, code, cancellationToken))
            return PlatformAccessResult.Invalid;

        var result = await CompleteBootstrapAsync(guard, user, cancellationToken);
        if (result == PlatformAccessResult.Success)
            await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task<PlatformAccessResult> ProvisionAsync(PlatformBootstrapRequest request, CancellationToken cancellationToken)
    {
        var initialized = await database.PlatformAccessGuards.AsNoTracking().SingleAsync(row => row.Id == 1, cancellationToken);
        if (await IsInitializedAsync(initialized, cancellationToken))
            return PlatformAccessResult.AlreadyInitialized;
        if (request.Name.Length is < 1 or > 160 ||
            !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(request.Email) ||
            request.Email.Length > 256)
            return PlatformAccessResult.Invalid;

        var deadline = Now.Add(VerificationWindow);
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
        if (!await SendCodeAsync(code))
            return PlatformAccessResult.EmailDeliveryFailed;

        var lastSent = Now;
        var resent = false;
        var verified = false;
        for (var attempt = 0; attempt < 5 && Now < deadline; attempt++)
        {
            var reply = request.ReadEmailCode()?.Trim();
            if (Now >= deadline || string.IsNullOrEmpty(reply))
                break;
            if (reply.Equals("R", StringComparison.OrdinalIgnoreCase))
            {
                if (!resent && Now - lastSent >= TimeSpan.FromSeconds(30))
                {
                    resent = true;
                    var replacement = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
                    if (!await SendCodeAsync(replacement))
                        return PlatformAccessResult.EmailDeliveryFailed;
                    code = replacement;
                    request.Notify?.Invoke("New email code sent. The earlier code is invalid.");
                }
                else
                    request.Notify?.Invoke("Resend is available once, at least 30 seconds after the first email.");
                continue;
            }
            if (CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(code), Encoding.UTF8.GetBytes(reply)))
            {
                verified = true;
                break;
            }
            request.Notify?.Invoke("Email code did not match. Try again or type R to resend.");
        }
        if (!verified)
            return PlatformAccessResult.EmailVerificationFailed;

        Task<bool> SendCodeAsync(string value) => email.SendVerificationAsync(
            new VerificationEmail(request.Email, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, null, AccountEmailKind.PlatformBootstrap, value), cancellationToken);

        var key = users.GenerateNewAuthenticatorKey();
        var setupDeadline = Now.Add(VerificationWindow);
        request.Notify?.Invoke("Email verified. You have five minutes to link your authenticator. Use a time-based code and enable automatic device time.");
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (Now >= setupDeadline)
                return PlatformAccessResult.AuthenticatorSetupExpired;
            var authenticator = request.ReadAuthenticatorCode(key);
            if (Now >= setupDeadline)
                return PlatformAccessResult.AuthenticatorSetupExpired;
            if (string.IsNullOrWhiteSpace(authenticator))
                return PlatformAccessResult.AuthenticatorFailed;

            var result = await TryCompleteProvisioningAsync(request, key, authenticator.Trim(), cancellationToken);
            if (result != PlatformAccessResult.AuthenticatorFailed)
                return result;

            database.ChangeTracker.Clear();
            if (attempt < 4)
                request.Notify?.Invoke("The code did not match. Keep the same authenticator entry and try a fresh six-digit code.");
        }
        return PlatformAccessResult.AuthenticatorFailed;
    }

    private async Task<PlatformAccessResult> TryCompleteProvisioningAsync(PlatformBootstrapRequest request,
        string key, string authenticator, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var guard = await LockGuardAsync(cancellationToken);
        if (await IsInitializedAsync(guard, cancellationToken))
            return PlatformAccessResult.AlreadyInitialized;
        var user = new RawnaqUser { Kind = UserKind.Staff, DisplayName = request.Name, Email = request.Email,
            UserName = request.Email, EmailConfirmed = true, LockoutEnabled = true };
        if (!(await users.CreateAsync(user, request.Password)).Succeeded)
            return PlatformAccessResult.IdentityRejected;
        await userStore.SetAuthenticatorKeyAsync(user, key, cancellationToken);
        if (!(await users.UpdateAsync(user)).Succeeded ||
            !string.Equals(await users.GetAuthenticatorKeyAsync(user), key, StringComparison.Ordinal))
            return PlatformAccessResult.AuthenticatorKeyUnavailable;
        if (!await proofs.ConsumeAuthenticatorAsync(user, authenticator, cancellationToken))
            return PlatformAccessResult.AuthenticatorFailed;
        if (!(await users.SetTwoFactorEnabledAsync(user, true)).Succeeded)
            return PlatformAccessResult.IdentityRejected;

        var result = await CompleteBootstrapAsync(guard, user, cancellationToken);
        if (result == PlatformAccessResult.Success)
            await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private async Task<PlatformAccessResult> CompleteBootstrapAsync(PlatformAccessGuard guard, RawnaqUser user, CancellationToken cancellationToken)
    {
        if (!(await users.AddToRoleAsync(user, PlatformAccess.SuperAdmin)).Succeeded ||
            !(await users.UpdateSecurityStampAsync(user)).Succeeded)
            return PlatformAccessResult.Invalid;
        guard.Initialized = true;
        AddAudit(null, user.Id, "bootstrap", null, PlatformAccess.SuperAdmin, "Initialization");
        var now = Now;
        await database.AccountSessions.Where(session => session.UserId == user.Id && session.RevokedAtUtc == null)
            .ExecuteUpdateAsync(update => update.SetProperty(session => session.RevokedAtUtc, now), cancellationToken);
        await database.SaveChangesAsync(cancellationToken);
        return PlatformAccessResult.Success;
    }

    private async Task<bool> IsInitializedAsync(PlatformAccessGuard guard, CancellationToken cancellationToken) =>
        guard.Initialized || await (from membership in database.UserRoles
                                    join role in database.Roles on membership.RoleId equals role.Id
                                    where role.Name == PlatformAccess.SuperAdmin
                                    select membership.UserId).AnyAsync(cancellationToken);

    internal async Task<bool> HasEligibleAdministratorAsync(CancellationToken cancellationToken, long? excluded = null)
    {
        var administrators = await (from user in Staff.AsNoTracking()
                                    join membership in database.UserRoles on user.Id equals membership.UserId
                                    join role in database.Roles on membership.RoleId equals role.Id
                                    where role.Name == PlatformAccess.SuperAdmin && user.IsActive && user.EmailConfirmed && user.TwoFactorEnabled
                                        && (excluded == null || user.Id != excluded)
                                    select user).ToListAsync(cancellationToken);
        foreach (var administrator in administrators)
        {
            var target = AccountSettings.IdentityTarget(administrator.Id);
            if (!await database.AccountDeletionRequests.AnyAsync(row => row.Target == target, cancellationToken) &&
                await EligibleAdministratorAsync(administrator) &&
                await AllowsAsync(administrator.Id, PlatformAccess.ManageStaff, cancellationToken) &&
                await AllowsAsync(administrator.Id, PlatformAccess.Home, cancellationToken))
                return true;
        }
        return false;
    }

    private async Task<bool> EligibleAdministratorAsync(RawnaqUser user) =>
        user is { IsActive: true, EmailConfirmed: true, TwoFactorEnabled: true } &&
        !string.IsNullOrWhiteSpace(await users.GetAuthenticatorKeyAsync(user));

    private async Task<bool> CredentialsValidAsync(RawnaqUser user, string password, string code, CancellationToken cancellationToken) =>
        password.Length <= 1024 && code.Length == 6 && code.All(char.IsAsciiDigit) &&
        await users.CheckPasswordAsync(user, password) &&
        await proofs.ConsumeAuthenticatorAsync(user, code, cancellationToken);

    internal async Task<bool> CanRunAiSampleAsync(long userId, CancellationToken token) =>
        await Staff.AsNoTracking().AnyAsync(user => user.Id == userId && user.IsActive && user.EmailConfirmed && user.TwoFactorEnabled, token) &&
        await AllowsAsync(userId, PlatformAccess.ReadAi, token) && await AllowsAsync(userId, PlatformAccess.ManageAi, token);

    private async Task<bool> AllowsAsync(long userId, string permission, CancellationToken cancellationToken)
    {
        var definition = PlatformAccess.Permissions.FirstOrDefault(value => value.Code == permission);
        if (definition is null)
            return false;

        var roleIds = database.UserRoles.Where(role => role.UserId == userId).Select(role => role.RoleId);
        var roles = await database.Roles.AsNoTracking().Where(role => roleIds.Contains(role.Id))
            .Select(role => role.Name!).ToListAsync(cancellationToken);
        if (!WithinRoleBoundary(definition, roles))
            return false;

        var individual = await database.PlatformUserPermissions.AsNoTracking()
            .Where(rule => rule.UserId == userId && rule.Code == permission)
            .Select(rule => (bool?)rule.Allowed).SingleOrDefaultAsync(cancellationToken);
        return individual ?? await database.PlatformRolePermissions.AsNoTracking()
            .AnyAsync(rule => roleIds.Contains(rule.RoleId) && rule.Code == permission, cancellationToken);
    }

    private static bool WithinRoleBoundary(PlatformPermission permission, IEnumerable<string> roles) =>
        roles.Contains(PlatformAccess.SuperAdmin) || (!permission.SuperAdminOnly && permission.DefaultRoles.Any(roles.Contains));

    internal async Task<PlatformAccessGuard> LockGuardAsync(CancellationToken cancellationToken)
    {
        var guards = await database.PlatformAccessGuards
            .FromSqlRaw("SELECT Id, Initialized FROM PlatformAccessGuards WHERE Id = 1 FOR UPDATE")
            .ToListAsync(cancellationToken);
        return guards.Single();
    }

    private async Task<(long UserId, string Hash)?> ReadActorAsync(CancellationToken cancellationToken)
    {
        var context = accessor.HttpContext;
        if (context?.User.HasClaim(IdentityAccess.StaffMfaClaim, "true") != true ||
            !long.TryParse(users.GetUserId(context.User), out var userId))
            return null;
        var ticket = await context.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        if (IdentitySessionEvents.SecretHash(ticket.Properties) is not { } hash)
            return null;
        var actor = (userId, hash);
        var stamp = context.User.FindFirst(users.Options.ClaimsIdentity.SecurityStampClaimType)?.Value;
        var storedStamp = await Staff.AsNoTracking()
            .Where(user => user.Id == userId && user.IsActive && user.EmailConfirmed && user.TwoFactorEnabled)
            .Select(user => user.SecurityStamp)
            .SingleOrDefaultAsync(cancellationToken);
        if (stamp is null || storedStamp is null || !string.Equals(storedStamp, stamp, StringComparison.Ordinal) ||
            await database.IsIdentityDeletionHeldAsync(userId, Now, cancellationToken) ||
            !await CurrentSession(actor).AnyAsync(cancellationToken))
            return null;
        return actor;
    }

    private IQueryable<AccountSession> CurrentSession((long UserId, string Hash) actor)
    {
        var now = Now;
        var idleCutoff = now.AddMinutes(-30);
        return database.AccountSessions.Where(session => session.UserId == actor.UserId && session.SecretHash == actor.Hash &&
            session.RevokedAtUtc == null && session.ExpiresAtUtc > now && session.LastActiveAtUtc > idleCutoff);
    }

    private Task<bool> RecentlyVerifiedAsync((long UserId, string Hash) actor, CancellationToken cancellationToken)
    {
        var now = Now;
        var cutoff = now.Subtract(VerificationWindow);
        return (from session in CurrentSession(actor)
                join verification in database.PlatformSessionVerifications on session.Id equals verification.SessionId
                where verification.VerifiedAtUtc > cutoff && verification.VerifiedAtUtc <= now
                select session.Id).AnyAsync(cancellationToken);
    }

    private void AddAudit(long? actor, long target, string action, string? before, string? after, string reason) =>
        database.AuditLog.Add(new PlatformAuditRecord
        {
            AtUtc = Now, ActorId = actor, EntityType = "User", TargetId = target, Action = action, Before = before, After = after,
            Reason = reason, CorrelationId = Activity.Current?.TraceId.ToString() ?? accessor.HttpContext?.TraceIdentifier ?? Guid.NewGuid().ToString("N")
        });

    private static string PermissionValue(string code, bool allowed) => $"{code}:{(allowed ? "allow" : "deny")}";
}
