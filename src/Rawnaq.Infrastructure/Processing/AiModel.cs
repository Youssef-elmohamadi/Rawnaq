using Microsoft.EntityFrameworkCore;
using Rawnaq.Domain.Projects;
using Rawnaq.Infrastructure.Accounts;

namespace Rawnaq.Infrastructure.Processing;

internal static class AiModel
{
    internal static void Configure(ModelBuilder model)
    {
        model.Entity<AiGate>(row =>
        {
            row.ToTable("AiQueueGate");
            row.Property(value => value.Id).ValueGeneratedNever();
        });
        model.Entity<AiProviderRecord>().ToTable("AiProviders");
        model.Entity<AiPromptRecord>(row =>
        {
            row.ToTable("AiPrompts");
            row.HasIndex(value => new { value.Service, value.Version }).IsUnique();
            row.HasIndex(value => new { value.Service, value.Active });
            row.Property(value => value.Template).HasMaxLength(3000);
        });
        model.Entity<AiWorkerRecord>(row =>
        {
            row.ToTable("AiWorkers");
            row.Property(value => value.Name).HasMaxLength(120);
            row.Property(value => value.SecretHash).HasMaxLength(64);
        });
        model.Entity<AiJob>(row =>
        {
            row.ToTable("AiJobs");
            row.HasIndex(value => new { value.AccountId, value.Quote }).IsUnique();
            row.HasIndex(value => new { value.AccountId, value.ProjectId, value.CreatedUtc });
            row.HasIndex(value => new { value.ActorId, value.CreatedUtc });
            row.HasOne<Project>().WithMany().HasForeignKey(value => new { value.AccountId, value.ProjectId })
                .HasPrincipalKey(value => new { value.AccountId, value.Id }).OnDelete(DeleteBehavior.Restrict);
            row.HasOne<RawnaqUser>().WithMany().HasForeignKey(value => value.ActorId).OnDelete(DeleteBehavior.Restrict);
            row.Property(value => value.SampleImageKey).HasMaxLength(40);
        });
        model.Entity<AiOperation>(row =>
        {
            row.ToTable("AiOperations");
            row.HasOne<AiJob>().WithMany().HasForeignKey(value => value.JobId).OnDelete(DeleteBehavior.Restrict);
            row.HasOne<AiProviderRecord>().WithMany().HasForeignKey(value => value.ProviderId).OnDelete(DeleteBehavior.Restrict);
            row.HasOne<AiPromptRecord>().WithMany().HasForeignKey(value => value.PromptId).OnDelete(DeleteBehavior.Restrict);
            row.HasIndex(value => new { value.State, value.AvailableUtc, value.Id });
            row.HasIndex(value => new { value.State, value.LeaseUntilUtc });
            row.HasIndex(value => new { value.WorkerId, value.State });
            row.HasIndex(value => new { value.JobId, value.State });
            row.Property(value => value.Model).HasMaxLength(100);
            row.Property(value => value.Language).HasMaxLength(2);
            row.Property(value => value.ResultKey).HasMaxLength(40);
            row.Property(value => value.ResultType).HasMaxLength(32);
            row.Property(value => value.ImageWarning).HasMaxLength(100);
        });
        model.Entity<AiAttempt>(row =>
        {
            row.ToTable("AiAttempts");
            row.Property(a => a.Model).HasMaxLength(100);
            row.Property(a => a.EstimatedCost).HasPrecision(19, 6);
            row.HasOne<AiOperation>().WithMany().HasForeignKey(value => value.OperationId).OnDelete(DeleteBehavior.Restrict);
            row.HasIndex(value => new { value.ProviderId, value.StartedUtc });
            row.HasIndex(value => new { value.ActorId, value.StartedUtc });
            row.HasIndex(value => new { value.WorkerId, value.ClaimRequest }).IsUnique();
            row.Property(value => value.ProviderCost).HasPrecision(19, 6);
            row.Property(value => value.Currency).HasMaxLength(3);
        });
        model.Entity<AiAssetNotice>(row =>
        {
            row.ToTable("AiAssetNotices");
            row.HasKey(value => new { value.JobId, value.Days });
            row.HasOne<AiJob>().WithMany().HasForeignKey(value => value.JobId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
