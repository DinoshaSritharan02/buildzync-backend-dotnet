using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class VariationRequestConfiguration : IEntityTypeConfiguration<VariationRequest>
{
    public void Configure(EntityTypeBuilder<VariationRequest> builder)
    {
        builder.ToTable("variation_requests");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.RelatedMilestoneId).HasColumnName("related_milestone_id").HasMaxLength(64);
        builder.Property(row => row.RequestCode).HasColumnName("request_code").HasMaxLength(32).IsRequired();
        builder.Property(row => row.Title).HasColumnName("title").HasMaxLength(200).IsRequired();
        builder.Property(row => row.Description).HasColumnName("description").HasColumnType("text").IsRequired();
        builder.Property(row => row.CostImpactMinorUnits).HasColumnName("cost_impact_minor_units").HasColumnType("bigint");
        builder.Property(row => row.TimeImpactDays).HasColumnName("time_impact_days");
        builder.Property(row => row.InitiatorRole).HasColumnName("initiator_role").HasMaxLength(32).IsRequired();
        builder.Property(row => row.InitiatorUserId).HasColumnName("initiator_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.InitiatorUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(24).IsRequired();
        builder.Property(row => row.OwnerApprovalStatus).HasColumnName("owner_approval_status").HasMaxLength(24).HasDefaultValue("Pending").IsRequired();
        builder.Property(row => row.ContractorApprovalStatus).HasColumnName("contractor_approval_status").HasMaxLength(24).HasDefaultValue("Pending").IsRequired();
        builder.Property(row => row.AppliedToContract).HasColumnName("applied_to_contract").HasDefaultValue(false);
        builder.Property(row => row.ApprovedAt).HasColumnName("approved_at").HasColumnType("timestamptz");
        builder.Property(row => row.DecidedByOwnerUserId).HasColumnName("decided_by_owner_user_id").HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.DecidedByOwnerUserId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.RejectionReason).HasColumnName("rejection_reason").HasColumnType("text");
        builder.Property(row => row.ProposalVersion).HasColumnName("proposal_version").HasDefaultValue(1).IsRequired();
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.RowVersion).HasColumnName("row_version").HasColumnType("bigint").HasDefaultValue(1L).IsConcurrencyToken();
        builder.HasIndex(row => new { row.ProjectId, row.RequestCode }).IsUnique();
    }
}
