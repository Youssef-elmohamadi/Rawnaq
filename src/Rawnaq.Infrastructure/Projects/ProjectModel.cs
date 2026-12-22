using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rawnaq.Domain.Projects;
using Rawnaq.Domain.Stores;
using Rawnaq.Infrastructure.Accounts;

namespace Rawnaq.Infrastructure.Projects;

internal static class ProjectModel
{
    internal static void Configure(ModelBuilder model)
    {
        model.Entity<Store>().HasAlternateKey(v => new { v.AccountId, v.Id });

        model.Entity<Project>(row =>
        {
            row.ToTable("Projects");
            row.HasAlternateKey(v => new { v.AccountId, v.Id });
            row.HasIndex(v => new { v.AccountId, v.CreationKey }).HasDatabaseName("UX_Projects_Creation").IsUnique();
            row.HasIndex(v => new { v.AccountId, v.Status, v.UpdatedAtUtc, v.Id }).HasDatabaseName("IX_Projects_Status");
            row.HasIndex(v => new { v.AccountId, v.StoreId, v.Id }).HasDatabaseName("IX_Projects_Store");
            row.HasIndex(v => v.CreatedBy).HasDatabaseName("IX_Projects_Creator");
            row.HasOne<Store>().WithMany().HasForeignKey(v => new { v.AccountId, v.StoreId }).HasPrincipalKey(v => new { v.AccountId, v.Id })
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_Projects_Stores");
            row.HasOne<RawnaqUser>().WithMany().HasForeignKey(v => v.CreatedBy)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_Projects_Creator");
            row.Property(v => v.CreationKey).HasColumnType("char(36)");
            row.Property(v => v.Version).IsConcurrencyToken();
            row.Property(v => v.Name).HasMaxLength(160);
            row.Property(v => v.Description).HasMaxLength(1000);
            row.Property(v => v.CreatedAtUtc).HasColumnType("datetime(6)");
            row.Property(v => v.UpdatedAtUtc).HasColumnType("datetime(6)");
            row.Property(v => v.ConfirmedAtUtc).HasColumnType("datetime(6)");
            Profile(row.ComplexProperty(v => v.Brand));
            Profile(row.ComplexProperty(v => v.Overrides));
        });

        model.Entity<CatalogUpload>(row =>
        {
            row.ToTable("ProjectUploads");
            row.HasAlternateKey(v => new { v.AccountId, v.ProjectId, v.Id });
            row.HasIndex(v => new { v.AccountId, v.ProjectId, v.Operation }).HasDatabaseName("UX_ProjectUploads_Operation").IsUnique();
            row.HasIndex(v => new { v.AccountId, v.ProjectId, v.Digest }).HasDatabaseName("IX_ProjectUploads_Digest");
            row.HasIndex(v => new { v.State, v.ExpiresAtUtc }).HasDatabaseName("IX_ProjectUploads_Expiry");
            row.HasOne<Project>().WithMany().HasForeignKey(v => new { v.AccountId, v.ProjectId }).HasPrincipalKey(v => new { v.AccountId, v.Id })
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_ProjectUploads_Project");
            row.Property(v => v.Operation).HasColumnType("char(36)");
            row.Property(v => v.Name).HasMaxLength(500);
            row.Property(v => v.StorageKey).HasMaxLength(40);
            row.Property(v => v.ExpiresAtUtc).HasColumnType("datetime(6)");
            row.Property(v => v.Digest).HasMaxLength(64);
            row.Property(v => v.MappingVersion).HasColumnType("char(36)");
        });

        model.Entity<CatalogProduct>(row =>
        {
            row.ToTable("ProjectProducts");
            row.HasAlternateKey(v => new { v.AccountId, v.ProjectId, v.Id });
            row.HasIndex(v => new { v.AccountId, v.ProjectId, v.UploadId, v.MappingVersion, v.SourceRow }).HasDatabaseName("UX_ProjectProducts_Source").IsUnique();
            row.HasIndex(v => new { v.AccountId, v.ProjectId, v.Sku, v.Id }).HasDatabaseName("IX_ProjectProducts_Sku");
            row.HasIndex(v => new { v.AccountId, v.ProjectId, v.Removed, v.Id }).HasDatabaseName("IX_ProjectProducts_List");
            row.HasOne<Project>().WithMany().HasForeignKey(v => new { v.AccountId, v.ProjectId }).HasPrincipalKey(v => new { v.AccountId, v.Id })
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_ProjectProducts_Project");
            row.HasOne<CatalogUpload>().WithMany().HasForeignKey(v => new { v.AccountId, v.ProjectId, v.UploadId }).HasPrincipalKey(v => new { v.AccountId, v.ProjectId, v.Id })
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_ProjectProducts_Upload");
            row.Property(v => v.MappingVersion).HasColumnType("char(36)");
            row.Property(v => v.Name).HasMaxLength(240);
            row.Property(v => v.Sku).HasMaxLength(160);
            row.Property(v => v.Category).HasMaxLength(240);
            row.Property(v => v.Issues).HasMaxLength(800);
        });

        model.Entity<CatalogImage>(row =>
        {
            row.ToTable("ProjectImages");
            row.HasIndex(v => new { v.AccountId, v.ProjectId, v.UploadId }).HasDatabaseName("IX_ProjectImages_Upload");
            row.HasIndex(v => new { v.AccountId, v.ProjectId, v.ProductId, v.Order, v.Id }).HasDatabaseName("IX_ProjectImages_Product");
            row.HasIndex(v => new { v.AccountId, v.ProjectId, v.Removed, v.Match, v.Id }).HasDatabaseName("IX_ProjectImages_Match");
            row.HasIndex(v => new { v.AccountId, v.ProjectId, v.Digest }).HasDatabaseName("IX_ProjectImages_Digest");
            row.HasOne<CatalogUpload>().WithMany().HasForeignKey(v => new { v.AccountId, v.ProjectId, v.UploadId }).HasPrincipalKey(v => new { v.AccountId, v.ProjectId, v.Id })
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_ProjectImages_Upload");
            row.HasOne<CatalogProduct>().WithMany().HasForeignKey(v => new { v.AccountId, v.ProjectId, v.ProductId }).HasPrincipalKey(v => new { v.AccountId, v.ProjectId, v.Id })
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_ProjectImages_Product");
            row.Property(v => v.Name).HasMaxLength(500);
            row.Property(v => v.StorageKey).HasMaxLength(40);
            row.Property(v => v.MediaType).HasMaxLength(32);
            row.Property(v => v.Digest).HasMaxLength(64);
        });

        model.Entity<CatalogMatchKey>(row =>
        {
            row.ToTable("ProjectMatchKeys");
            row.HasKey(v => new { v.AccountId, v.ProjectId, v.ProductId, v.Digest });
            row.HasIndex(v => new { v.AccountId, v.ProjectId, v.Digest, v.ProductId }).HasDatabaseName("IX_ProjectMatchKeys_Digest");
            row.HasOne<CatalogProduct>().WithMany().HasForeignKey(v => new { v.AccountId, v.ProjectId, v.ProductId }).HasPrincipalKey(v => new { v.AccountId, v.ProjectId, v.Id })
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_ProjectMatchKeys_Product");
            row.Property(v => v.Digest).HasMaxLength(64);
        });
    }

    private static void Profile(ComplexPropertyBuilder<StoreProfile> profile)
    {
        profile.Property(v => v.PrimaryColor).HasMaxLength(7);
        profile.Property(v => v.SecondaryColor).HasMaxLength(7);
        profile.Property(v => v.Audience).HasMaxLength(400);
        profile.Property(v => v.Instructions).HasMaxLength(2000);
    }
}
