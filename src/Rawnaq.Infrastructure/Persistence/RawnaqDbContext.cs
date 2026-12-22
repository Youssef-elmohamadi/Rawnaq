using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using MySql.EntityFrameworkCore.Extensions;
using Rawnaq.Domain.Accounts;
using Rawnaq.Infrastructure.Accounts;
using Rawnaq.Domain.Stores;
using Rawnaq.Infrastructure.Projects;
using Rawnaq.Infrastructure.Billing;
using Rawnaq.Infrastructure.Processing;

namespace Rawnaq.Infrastructure.Persistence;

public sealed class RawnaqDbContext(DbContextOptions<RawnaqDbContext> options)
    : IdentityDbContext<RawnaqUser, IdentityRole<long>, long>(options)
{
    internal DbSet<Store> Stores => Set<Store>();
    public DbSet<Account> Accounts => Set<Account>();
    internal DbSet<RegistrationConsent> RegistrationConsents => Set<RegistrationConsent>();
    internal DbSet<VerificationOutbox> VerificationOutbox => Set<VerificationOutbox>();
    internal DbSet<AccountSession> AccountSessions => Set<AccountSession>();
    internal DbSet<RecoveryRequest> RecoveryRequests => Set<RecoveryRequest>();
    internal DbSet<PlatformPermissionRecord> PlatformPermissions => Set<PlatformPermissionRecord>();
    internal DbSet<PlatformRolePermission> PlatformRolePermissions => Set<PlatformRolePermission>();
    internal DbSet<PlatformUserPermission> PlatformUserPermissions => Set<PlatformUserPermission>();
    internal DbSet<PlatformAccessGuard> PlatformAccessGuards => Set<PlatformAccessGuard>();
    internal DbSet<PlatformSessionVerification> PlatformSessionVerifications => Set<PlatformSessionVerification>();
    internal DbSet<PlatformAuditRecord> AuditLog => Set<PlatformAuditRecord>();
    internal DbSet<MerchantMembership> MerchantMemberships => Set<MerchantMembership>();
    internal DbSet<MerchantInvitation> MerchantInvitations => Set<MerchantInvitation>();
    internal DbSet<MerchantTeamAudit> MerchantTeamAudit => Set<MerchantTeamAudit>();
    internal DbSet<MerchantInvitationDelivery> MerchantInvitationDeliveries => Set<MerchantInvitationDelivery>();
    internal DbSet<TwoFactorProof> TwoFactorProofs => Set<TwoFactorProof>();
    internal DbSet<TwoFactorRecoveryCode> TwoFactorRecoveryCodes => Set<TwoFactorRecoveryCode>();
    internal DbSet<StaffAuthenticatorEnrollment> StaffAuthenticatorEnrollments => Set<StaffAuthenticatorEnrollment>();
    internal DbSet<TwoFactorAudit> TwoFactorAudit => Set<TwoFactorAudit>();
    internal DbSet<UserNotificationPreference> UserNotificationPreferences => Set<UserNotificationPreference>();
    internal DbSet<EmailChangeRequest> EmailChangeRequests => Set<EmailChangeRequest>();
    internal DbSet<AccountDeletionRequest> AccountDeletionRequests => Set<AccountDeletionRequest>();
    internal DbSet<AccountEmailDelivery> AccountEmailDeliveries => Set<AccountEmailDelivery>();
    internal DbSet<AttemptWindow> AttemptWindows => Set<AttemptWindow>();

    internal IQueryable<MerchantMembership> ActiveMerchantMemberships(long userId) =>
        MerchantMemberships.Where(membership => membership.UserId == userId &&
            membership.IsActive && membership.Status == MerchantMembershipStatus.Active &&
            Accounts.Any(account => account.Id == membership.AccountId && account.IsActive));

    internal Task<bool> IsTenantDeletionOpenAsync(long accountId, CancellationToken cancellationToken)
    {
        var target = AccountSettings.TenantTarget(accountId);
        return AccountDeletionRequests.AnyAsync(row => row.Target == target, cancellationToken);
    }

    internal Task<bool> IsTenantDeletionHeldAsync(long accountId, DateTime now, CancellationToken cancellationToken)
    {
        var target = AccountSettings.TenantTarget(accountId);
        return AccountDeletionRequests.AnyAsync(row => row.Target == target && row.ExecuteAfterUtc <= now, cancellationToken);
    }

    internal Task<bool> IsIdentityDeletionHeldAsync(long userId, DateTime now, CancellationToken cancellationToken)
    {
        var target = AccountSettings.IdentityTarget(userId);
        return AccountDeletionRequests.AnyAsync(row => row.Target == target && row.ExecuteAfterUtc <= now, cancellationToken);
    }

    internal Task<bool> IsIdentityDeletionOpenAsync(long userId, CancellationToken cancellationToken)
    {
        var target = AccountSettings.IdentityTarget(userId);
        return AccountDeletionRequests.AnyAsync(row => row.Target == target, cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        if (DatabaseProvider.For(this) == DatabaseEngine.MariaDb)
            MySqlModelBuilderExtensions.HasCharSet(builder, "utf8mb4");
        else
            MySQLModelBuilderExtensions.HasCharSet(builder, "utf8mb4");
        builder.Entity<AttemptWindow>(window =>
        {
            window.ToTable("IdentityAttemptWindows").HasKey(row => row.Digest);
            window.Property(row => row.Digest).IsFixedLength().HasMaxLength(64);
            window.HasIndex(row => row.ExpiresAtUtc);
        });

        builder.Entity<Store>(store =>
        {
            store.ToTable("Stores");
            store.HasOne<Account>().WithMany().HasForeignKey(value => value.AccountId).OnDelete(DeleteBehavior.Restrict);
            store.HasIndex(value => new { value.AccountId, value.CreationKey }).IsUnique();
            store.HasIndex(value => new { value.AccountId, value.Archived, value.UpdatedAtUtc, value.Id });
            store.HasIndex(value => new { value.AccountId, value.Name, value.Id });
            store.Property(value => value.Version).IsConcurrencyToken();
            store.Property(value => value.Name).HasMaxLength(160);
            store.Property(value => value.Website).HasMaxLength(500);
            store.Property(value => value.Category).HasMaxLength(120);
            store.Property(value => value.Description).HasMaxLength(1000);
            store.Property(value => value.LogoKey).HasMaxLength(32);
            store.ComplexProperty(value => value.Profile, profile =>
            {
                profile.Property(value => value.PrimaryColor).HasMaxLength(7);
                profile.Property(value => value.SecondaryColor).HasMaxLength(7);
                profile.Property(value => value.Audience).HasMaxLength(400);
                profile.Property(value => value.Instructions).HasMaxLength(2000);
            });
        });

        builder.Entity<Account>(account =>
        {
            account.ToTable("Accounts");
            account.Property(value => value.CreatedAtUtc).HasColumnType("datetime(6)");
            account.Property(value => value.DisplayName).HasMaxLength(160).HasDefaultValue("");
        });
        ProjectModel.Configure(builder);
        BillingModel.Configure(builder);
        AiModel.Configure(builder);

        builder.Entity<UserNotificationPreference>(preferences =>
        {
            preferences.ToTable("UserNotificationPreferences").HasKey(value => new { value.UserId, value.Event, value.Channel });
            preferences.HasOne<RawnaqUser>().WithMany().HasForeignKey(value => value.UserId);
        });
        builder.Entity<EmailChangeRequest>(request =>
        {
            request.ToTable("EmailChangeRequests").HasKey(value => value.UserId);
            request.HasIndex(value => value.Digest).IsUnique();
            request.Property(value => value.Digest).IsFixedLength().HasMaxLength(64);
            request.Property(value => value.Address).HasMaxLength(256);
            request.Property(value => value.SecurityStamp).HasMaxLength(128);
            request.HasOne<RawnaqUser>().WithOne().HasForeignKey<EmailChangeRequest>(value => value.UserId);
        });
        builder.Entity<AccountDeletionRequest>(request =>
        {
            request.ToTable("AccountDeletionRequests").HasKey(value => value.Target);
            request.Property(value => value.Target).HasMaxLength(32);
            request.HasIndex(value => value.ExecuteAfterUtc);
        });
        builder.Entity<AccountEmailDelivery>(delivery =>
        {
            delivery.ToTable("AccountEmailDeliveries").HasKey(value => value.Id);
            delivery.Property(value => value.Id).IsFixedLength().HasMaxLength(64);
            delivery.Property(value => value.RequestDigest).IsFixedLength().HasMaxLength(64);
            delivery.HasIndex(value => new { value.AvailableAtUtc, value.LeaseUntilUtc });
        });

        builder.Entity<RawnaqUser>(user =>
        {
            user.Property(value => value.LockoutEnd).HasColumnType("datetime");
            user.ToTable("AspNetUsers", table => table.HasCheckConstraint(
                "CK_AspNetUsers_Kind", "Kind IN (1, 2)"));
            user.Property(value => value.Email).IsRequired();
            user.Property(value => value.NormalizedEmail).IsRequired();
            user.HasIndex(value => value.NormalizedEmail).IsUnique();
            user.Property(value => value.DisplayName).HasMaxLength(160);
            user.Property(value => value.Locale).HasMaxLength(16);
            user.Property(value => value.Theme).HasMaxLength(16);
            user.Property(value => value.OnboardingCompletedAtUtc).HasColumnType("datetime(6)");
        });

        builder.Entity<RegistrationConsent>(consent =>
        {
            consent.ToTable("RegistrationConsents");
            consent.HasKey(value => value.UserId);
            consent.Property(value => value.TermsVersion).HasMaxLength(64);
            consent.Property(value => value.PrivacyVersion).HasMaxLength(64);
            consent.Property(value => value.AcceptedAtUtc).HasColumnType("datetime(6)");
            consent.HasOne<RawnaqUser>().WithOne().HasForeignKey<RegistrationConsent>(value => value.UserId);
        });
        builder.Entity<VerificationOutbox>(outbox =>
        {
            outbox.ToTable("VerificationOutbox");
            outbox.HasIndex(value => new { value.UserId, value.RequestedAtUtc });
            outbox.Property(value => value.RequestedAtUtc).HasColumnType("datetime(6)");
            outbox.Property(value => value.SentAtUtc).HasColumnType("datetime(6)");
            outbox.HasOne<RawnaqUser>().WithMany().HasForeignKey(value => value.UserId);
        });

        builder.Entity<RecoveryRequest>(request =>
        {
            request.ToTable("PasswordRecoveryRequests");
            request.HasIndex(value => value.Digest).IsUnique();
            request.HasIndex(value => new { value.UserId, value.RequestedAtUtc });
            request.Property(value => value.Digest).IsFixedLength().HasMaxLength(64);
            request.Property(value => value.SecurityStamp).HasMaxLength(128);
            request.Property(value => value.RequestedAtUtc).HasColumnType("datetime(6)");
            request.Property(value => value.ExpiresAtUtc).HasColumnType("datetime(6)");
            request.Property(value => value.ClosedAtUtc).HasColumnType("datetime(6)");
            request.HasOne<RawnaqUser>().WithMany().HasForeignKey(value => value.UserId);
        });

        builder.Entity<AccountSession>(session =>
        {
            session.ToTable("AccountSessions");
            session.HasKey(value => value.Id);
            session.HasIndex(value => value.SecretHash).IsUnique();
            session.HasIndex(value => new { value.UserId, value.CreatedAtUtc });
            session.Property(value => value.SecretHash).IsFixedLength().HasMaxLength(64);
            session.Property(value => value.Device).HasMaxLength(12);
            session.Property(value => value.Browser).HasMaxLength(12);
            session.Property(value => value.CreatedAtUtc).HasColumnType("datetime(6)");
            session.Property(value => value.LastActiveAtUtc).HasColumnType("datetime(6)");
            session.Property(value => value.ExpiresAtUtc).HasColumnType("datetime(6)");
            session.Property(value => value.RevokedAtUtc).HasColumnType("datetime(6)");
            session.Property(value => value.FailedVerifications).HasDefaultValue(0);
            session.HasOne<RawnaqUser>().WithMany().HasForeignKey(value => value.UserId);
        });

        builder.Entity<IdentityUserLogin<long>>(login =>
        {
            login.Property(value => value.LoginProvider).HasMaxLength(128);
            login.Property(value => value.ProviderKey).HasMaxLength(128);
        });
        builder.Entity<IdentityUserToken<long>>(token =>
        {
            token.Property(value => value.LoginProvider).HasMaxLength(128);
            token.Property(value => value.Name).HasMaxLength(128);
        });

        builder.Entity<PlatformPermissionRecord>(permission =>
        {
            permission.HasKey(value => value.Code);
            permission.Property(value => value.Code).HasMaxLength(100);
        });
        builder.Entity<PlatformRolePermission>(permission =>
        {
            permission.HasKey(value => new { value.RoleId, value.Code });
            permission.HasOne<IdentityRole<long>>().WithMany().HasForeignKey(value => value.RoleId);
            permission.HasOne<PlatformPermissionRecord>().WithMany().HasForeignKey(value => value.Code);
        });
        builder.Entity<PlatformUserPermission>(permission =>
        {
            permission.HasKey(value => new { value.UserId, value.Code });
            permission.HasOne<RawnaqUser>().WithMany().HasForeignKey(value => value.UserId);
            permission.HasOne<PlatformPermissionRecord>().WithMany().HasForeignKey(value => value.Code);
        });
        builder.Entity<PlatformAccessGuard>(guard => guard.Property(value => value.Id).ValueGeneratedNever());
        builder.Entity<TwoFactorProof>(proof =>
        {
            proof.HasKey(row => new { row.UserId, row.Digest });
            proof.Property(row => row.Digest).HasMaxLength(64).IsFixedLength();
            proof.Property(row => row.AcceptedAtUtc).HasColumnType("datetime(6)");
            proof.HasOne<RawnaqUser>().WithMany().HasForeignKey(row => row.UserId);
        });
        builder.Entity<TwoFactorRecoveryCode>(code =>
        {
            code.HasKey(row => new { row.UserId, row.Digest });
            code.Property(row => row.Digest).HasMaxLength(64).IsFixedLength();
            code.HasOne<RawnaqUser>().WithMany().HasForeignKey(row => row.UserId);
        });
        builder.Entity<StaffAuthenticatorEnrollment>(enrollment =>
        {
            enrollment.HasKey(row => row.UserId);
            enrollment.Property(row => row.Digest).HasMaxLength(64).IsFixedLength();
            enrollment.Property(row => row.ExpiresAtUtc).HasColumnType("datetime(6)");
            enrollment.HasOne<RawnaqUser>().WithOne().HasForeignKey<StaffAuthenticatorEnrollment>(row => row.UserId);
        });
        builder.Entity<TwoFactorAudit>(audit =>
        {
            audit.ToTable("TwoFactorAudit");
            audit.Property(row => row.Action).HasMaxLength(32);
            audit.Property(row => row.AtUtc).HasColumnType("datetime(6)");
            audit.HasIndex(row => new { row.UserId, row.AtUtc });
        });
        builder.Entity<MerchantMembership>(membership =>
        {
            membership.ToTable("MerchantMemberships", table =>
            {
                table.HasCheckConstraint("CK_MerchantMembership_Role", "Role BETWEEN 1 AND 5");
                table.HasCheckConstraint("CK_MerchantMembership_Status", "Status IN (1, 2, 3)");
            });
            membership.HasKey(value => new { value.AccountId, value.UserId });
            membership.HasIndex(value => new { value.UserId, value.IsActive });
            membership.Property(value => value.Status).HasDefaultValue(MerchantMembershipStatus.Active);
            membership.Property(value => value.JoinedAtUtc).HasColumnType("datetime(6)");
            membership.HasOne<Account>().WithMany().HasForeignKey(value => value.AccountId).OnDelete(DeleteBehavior.Restrict);
            membership.HasOne<RawnaqUser>().WithMany().HasForeignKey(value => value.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<MerchantInvitation>(invitation =>
        {
            invitation.Property(value => value.Address).HasMaxLength(256);
            invitation.Property(value => value.NormalizedAddress).HasMaxLength(256);
            invitation.Property(value => value.Digest).HasMaxLength(64).IsFixedLength();
            invitation.Property(value => value.SentAtUtc).HasColumnType("datetime(6)");
            invitation.Property(value => value.ExpiresAtUtc).HasColumnType("datetime(6)");
            invitation.Property(value => value.ClosedAtUtc).HasColumnType("datetime(6)");
            invitation.HasIndex(value => value.Digest).IsUnique();
            invitation.HasIndex(value => new { value.AccountId, value.NormalizedAddress });
            invitation.HasOne<Account>().WithMany().HasForeignKey(value => value.AccountId).OnDelete(DeleteBehavior.Restrict);
            invitation.HasOne<MerchantMembership>().WithMany().HasForeignKey(value => new { value.AccountId, UserId = value.IssuerId }).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<MerchantTeamAudit>(audit =>
        {
            audit.ToTable("MerchantTeamAudit");
            audit.Property(value => value.Action).HasMaxLength(32);
            audit.Property(value => value.AtUtc).HasColumnType("datetime(6)");
            audit.HasIndex(value => new { value.AccountId, value.AtUtc });
            audit.HasOne<Account>().WithMany().HasForeignKey(value => value.AccountId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<MerchantInvitationDelivery>(delivery =>
        {
            delivery.HasKey(row => row.InvitationId);
            delivery.Property(row => row.Digest).HasMaxLength(64).IsFixedLength();
            delivery.Property(row => row.Locale).HasMaxLength(16);
            delivery.Property(row => row.AvailableAtUtc).HasColumnType("datetime(6)");
            delivery.Property(row => row.LeaseUntilUtc).HasColumnType("datetime(6)");
            delivery.HasIndex(row => new { row.AvailableAtUtc, row.LeaseUntilUtc });
            delivery.HasOne<MerchantInvitation>().WithOne().HasForeignKey<MerchantInvitationDelivery>(row => row.InvitationId);
        });
        builder.Entity<PlatformSessionVerification>(verification =>
        {
            verification.HasKey(value => value.SessionId);
            verification.Property(value => value.VerifiedAtUtc).HasColumnType("datetime(6)");
            verification.HasOne<AccountSession>().WithOne().HasForeignKey<PlatformSessionVerification>(value => value.SessionId);
        });
        builder.Entity<PlatformAuditRecord>(audit =>
        {
            audit.ToTable("AuditLog");
            audit.Property(value => value.AtUtc).HasColumnType("datetime(6)");
            audit.Property(value => value.EntityType).HasMaxLength(32).HasDefaultValue("User");
            audit.Property(value => value.Action).HasMaxLength(32);
            audit.Property(value => value.Before).HasMaxLength(120);
            audit.Property(value => value.After).HasMaxLength(120);
            audit.Property(value => value.Reason).HasMaxLength(200);
            audit.Property(value => value.CorrelationId).HasMaxLength(64);
            audit.HasIndex(value => new { value.ActorId, value.AtUtc });
            audit.HasIndex(value => new { value.TargetId, value.AtUtc });
            audit.HasIndex(value => new { value.EntityType, value.TargetId, value.AtUtc });
            audit.HasIndex(value => new { value.AtUtc, value.Id });
        });
    }
}
