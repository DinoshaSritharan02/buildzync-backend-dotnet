using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class MilestoneConfiguration : IEntityTypeConfiguration<Milestone>
{
    public void Configure(EntityTypeBuilder<Milestone> builder)
    {
        builder.ToTable("milestones");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.WorkPackageId).HasColumnName("work_package_id").HasMaxLength(64).IsRequired();
        builder.HasOne<WorkPackage>().WithMany().HasForeignKey(row => row.WorkPackageId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.Title).HasColumnName("title").HasMaxLength(180).IsRequired();
        builder.Property(row => row.SequenceOrder).HasColumnName("sequence_order");
        builder.Property(row => row.WeightPercentage).HasColumnName("weight_percentage").HasColumnType("numeric(5,2)").HasPrecision(5, 2);
        builder.Property(row => row.TargetDate).HasColumnName("target_date").HasColumnType("date");
        builder.Property(row => row.RevisedTargetDate).HasColumnName("revised_target_date").HasColumnType("date");
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
        builder.Property(row => row.PlannedAmountMinorUnits).HasColumnName("planned_amount_minor_units").HasColumnType("bigint");
        builder.Property(row => row.TotalClaimableAmountMinorUnits).HasColumnName("total_claimable_amount_minor_units").HasColumnType("bigint");
        builder.Property(row => row.IsLocked).HasColumnName("is_locked").HasDefaultValue(false);
        builder.Property(row => row.ApprovedByOwnerAt).HasColumnName("approved_by_owner_at").HasColumnType("timestamptz");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.BaselineLockedAt).HasColumnName("baseline_locked_at").HasColumnType("timestamptz");
        builder.Property(row => row.RowVersion).HasColumnName("row_version").HasColumnType("bigint").HasDefaultValue(1L).IsConcurrencyToken();
    }
}
