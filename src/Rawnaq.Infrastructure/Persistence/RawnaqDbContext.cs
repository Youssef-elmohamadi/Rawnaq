using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using MySql.EntityFrameworkCore.Extensions;
using Rawnaq.Domain.Accounts;
using Rawnaq.Infrastructure.Accounts;

namespace Rawnaq.Infrastructure.Persistence;

public sealed class RawnaqDbContext(DbContextOptions<RawnaqDbContext> options)
    : IdentityDbContext<RawnaqUser, IdentityRole<long>, long>(options)
{
    public DbSet<Account> Accounts => Set<Account>();
    internal DbSet<RegistrationConsent> RegistrationConsents => Set<RegistrationConsent>();
    internal DbSet<VerificationOutbox> VerificationOutbox => Set<VerificationOutbox>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.HasCharSet("utf8mb4");

        builder.Entity<Account>(account =>
        {
            account.ToTable("Accounts");
            account.Property(value => value.CreatedAtUtc).HasColumnType("datetime(6)");
        });

        builder.Entity<RawnaqUser>(user =>
        {
            user.ToTable("AspNetUsers", table => table.HasCheckConstraint(
                "CK_AspNetUsers_AccountKind",
                "(Kind = 1 AND AccountId IS NOT NULL) OR (Kind = 2 AND AccountId IS NULL)"));
            user.Property(value => value.Email).IsRequired();
            user.Property(value => value.NormalizedEmail).IsRequired();
            user.HasIndex(value => value.NormalizedEmail).IsUnique();
            user.Property(value => value.DisplayName).HasMaxLength(160);
            user.Property(value => value.Locale).HasMaxLength(16);
            user.Property(value => value.Theme).HasMaxLength(16);
            user.Property(value => value.OnboardingCompletedAtUtc).HasColumnType("datetime(6)");
            user.HasOne(value => value.Account).WithMany().HasForeignKey(value => value.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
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
    }
}
