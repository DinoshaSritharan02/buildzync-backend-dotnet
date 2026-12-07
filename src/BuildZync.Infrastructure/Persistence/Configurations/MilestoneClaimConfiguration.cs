using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class MilestoneClaimConfiguration : IEntityTypeConfiguration<MilestoneClaim>
{
    public void Configure(EntityTypeBuilder<MilestoneClaim> builder)
    {
        builder.ToTable("milestone_claims", table =>
        {
            table.HasCheckConstraint("ck_milestone_claims_total_claimed_minor_units", "total_claimed_minor_units >= 0");
            table.HasCheckConstraint("ck_milestone_claims_component_amounts", "base_amount_minor_units >= 0 AND variation_amount_minor_units >= 0 AND unforeseen_amount_minor_units >= 0");
        });

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.MilestoneId).HasColumnName("milestone_id").HasMaxLength(64);
        builder.HasOne<Milestone>().WithMany().HasForeignKey(row => row.MilestoneId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ClaimNumber).HasColumnName("claim_number").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ClaimType).HasColumnName("claim_type").HasMaxLength(32).HasDefaultValue("MilestoneProgress").IsRequired();
        builder.Property(row => row.BaseAmountMinorUnits).HasColumnName("base_amount_minor_units").HasColumnType("bigint");
        builder.Property(row => row.VariationAmountMinorUnits).HasColumnName("variation_amount_minor_units").HasColumnType("bigint").HasDefaultValue(0L);
        builder.Property(row => row.UnforeseenAmountMinorUnits).HasColumnName("unforeseen_amount_minor_units").HasColumnType("bigint").HasDefaultValue(0L);
        builder.Property(row => row.TotalClaimedMinorUnits).HasColumnName("total_claimed_minor_units").HasColumnType("bigint");
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
        builder.Property(row => row.SubmittedAt).HasColumnName("submitted_at").HasColumnType("timestamptz").IsRequired(false);
        builder.Property(row => row.ApprovedAt).HasColumnName("approved_at").HasColumnType("timestamptz");
        builder.Property(row => row.RejectionReason).HasColumnName("rejection_reason").HasColumnType("text");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.SourceReferenceId).HasColumnName("source_reference_id").HasMaxLength(64);
        builder.Property(row => row.ApprovedByOwnerUserId).HasColumnName("approved_by_owner_user_id").HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ApprovedByOwnerUserId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.RowVersion).HasColumnName("row_version").HasColumnType("bigint").HasDefaultValue(1L).IsConcurrencyToken();
        builder.HasIndex(row => new { row.ProjectId, row.ClaimNumber }).IsUnique();
    }
}
