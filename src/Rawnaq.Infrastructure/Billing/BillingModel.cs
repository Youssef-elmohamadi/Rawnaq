using Microsoft.EntityFrameworkCore;
using Rawnaq.Domain.Accounts;
using Rawnaq.Domain.Billing;
using Rawnaq.Domain.Projects;
using Rawnaq.Infrastructure.Accounts;

namespace Rawnaq.Infrastructure.Billing;

internal static class BillingModel
{
    public static void Configure(ModelBuilder model)
    {
        model.Entity<CreditWallet>(row =>
        {
            row.ToTable("CreditWallets", table => table.HasCheckConstraint("CK_CreditWallets_Balances",
                "Available >= 0 AND Reserved >= 0 AND Purchased >= 0 AND Consumed >= 0 AND Promotional >= 0 AND Refunded >= 0"));
            row.HasKey(value => value.AccountId);
            row.Property(value => value.AccountId).ValueGeneratedNever();
            row.HasOne<Account>().WithOne().HasForeignKey<CreditWallet>(value => value.AccountId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<CreditLedger>(row =>
        {
            row.ToTable("CreditLedger", table => table.HasCheckConstraint("CK_CreditLedger_Balances",
                "`Before` >= 0 AND `After` >= 0 AND ReservedBefore >= 0 AND ReservedAfter >= 0"));
            row.HasIndex(value => value.Reference).IsUnique();
            row.HasIndex(value => new { value.AccountId, value.RequestKey }).IsUnique();
            row.HasIndex(value => new { value.AccountId, value.AtUtc, value.Id });
            row.HasIndex(value => new { value.AccountId, value.ProjectId, value.Kind });
            row.HasOne<CreditWallet>().WithMany().HasForeignKey(value => value.AccountId).OnDelete(DeleteBehavior.Restrict);
            row.HasOne<Project>().WithMany().HasForeignKey(value => new { value.AccountId, value.ProjectId })
                .HasPrincipalKey(value => new { value.AccountId, value.Id }).OnDelete(DeleteBehavior.Restrict);
            row.HasOne<RawnaqUser>().WithMany().HasForeignKey(value => value.ActorId).OnDelete(DeleteBehavior.Restrict);
            row.Property(value => value.RequestKey).HasMaxLength(80);
            row.Property(value => value.Reason).HasMaxLength(400);
        });
        model.Entity<ServicePrice>(row =>
        {
            row.ToTable("ServicePrices", table => table.HasCheckConstraint("CK_ServicePrices_Cost",
                "(Credits IS NULL OR Credits >= 0) AND (ProviderCost IS NULL OR ProviderCost >= 0) AND (Active = 0 OR Credits IS NOT NULL)"));
            row.HasKey(value => new { value.Service, value.Version });
            row.HasIndex(value => new { value.Service, value.EffectiveUtc, value.Version });
            row.Property(value => value.ArabicName).HasMaxLength(120);
            row.Property(value => value.EnglishName).HasMaxLength(120);
            row.Property(value => value.ProviderCost).HasPrecision(19, 4);
            row.Property(value => value.Currency).HasMaxLength(3);
        });
        model.Entity<PackageRecord>(row =>
        {
            row.ToTable("CreditPackages", table => table.HasCheckConstraint("CK_CreditPackages_Values", "Credits > 0 AND Bonus >= 0 AND Price > 0"));
            row.HasIndex(value => new { value.Active, value.Position, value.Id });
            row.Property(value => value.Price).HasPrecision(19, 4);
            row.Property(value => value.Currency).HasMaxLength(3);
        });
        model.Entity<ChannelRecord>().ToTable("PaymentChannels");
        model.Entity<PurchaseRecord>(row =>
        {
            row.ToTable("CreditPurchases", table => table.HasCheckConstraint("CK_CreditPurchases_Values", "CreditUnits > 0 AND AmountDue > 0"));
            row.HasIndex(value => new { value.AccountId, value.Reference }).IsUnique();
            row.HasIndex(value => new { value.ChannelId, value.ApprovedReference }).IsUnique();
            row.HasIndex(value => new { value.AccountId, value.ChannelId, value.NormalizedReference, value.Status }, "IX_CreditPurchases_RequestReference");
            row.HasIndex(value => new { value.AccountId, value.CreatedUtc, value.Id });
            row.HasIndex(value => new { value.Status, value.CreatedUtc, value.Id });
            row.HasOne<CreditWallet>().WithMany().HasForeignKey(value => value.AccountId).OnDelete(DeleteBehavior.Restrict);
            row.HasOne<RawnaqUser>().WithMany().HasForeignKey(value => value.MerchantId).OnDelete(DeleteBehavior.Restrict);
            row.HasOne<RawnaqUser>().WithMany().HasForeignKey(value => value.DecidedBy).OnDelete(DeleteBehavior.Restrict);
            row.HasOne<PackageRecord>().WithMany().HasForeignKey(value => value.PackageId).OnDelete(DeleteBehavior.Restrict);
            row.HasOne<ChannelRecord>().WithMany().HasForeignKey(value => value.ChannelId).OnDelete(DeleteBehavior.Restrict);
            row.Property(value => value.PaymentReference).HasMaxLength(100);
            row.Property(value => value.NormalizedReference).HasMaxLength(100);
            row.Property(value => value.ApprovedReference).HasMaxLength(100);
            row.Property(value => value.ReceiptKey).HasMaxLength(40);
            row.Property(value => value.ReceiptType).HasMaxLength(32);
            row.Property(value => value.Reason).HasMaxLength(400);
            row.Property(value => value.AmountDue).HasPrecision(19, 4);
            row.Property(value => value.Currency).HasMaxLength(3);
        });
        model.Entity<QuoteRecord>(row =>
        {
            row.ToTable("CreditQuotes", table => table.HasCheckConstraint("CK_CreditQuotes_Required", "Required >= 0"));
            row.HasKey(value => value.Reference);
            row.HasAlternateKey(value => new { value.AccountId, value.Reference });
            row.HasIndex(value => new { value.AccountId, value.ProjectId, value.ExpiresUtc });
            row.HasOne<Project>().WithMany().HasForeignKey(value => new { value.AccountId, value.ProjectId })
                .HasPrincipalKey(value => new { value.AccountId, value.Id }).OnDelete(DeleteBehavior.Restrict);
            row.HasOne<RawnaqUser>().WithMany().HasForeignKey(value => value.MerchantId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ReservationRecord>(row =>
        {
            row.ToTable("CreditReservations");
            row.HasIndex(value => new { value.AccountId, value.Quote }).IsUnique();
            row.HasIndex(value => new { value.AccountId, value.Operation }).IsUnique();
            row.HasIndex(value => new { value.State, value.ExpiresUtc });
            row.HasOne<QuoteRecord>().WithMany().HasForeignKey(value => new { value.AccountId, value.Quote })
                .HasPrincipalKey(value => new { value.AccountId, value.Reference }).OnDelete(DeleteBehavior.Restrict);
            row.Property(value => value.SettlementDigest).HasMaxLength(64);
        });
        model.Entity<TrialUse>(row =>
        {
            row.ToTable("CreditTrialUses");
            row.HasKey(value => new { value.MerchantId, value.ProductId, value.ImageKey });
            row.HasOne<ReservationRecord>().WithMany().HasForeignKey(value => value.ReservationId).OnDelete(DeleteBehavior.Restrict);
            row.HasOne<RawnaqUser>().WithMany().HasForeignKey(value => value.MerchantId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
