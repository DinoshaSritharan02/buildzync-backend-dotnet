using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Procurement;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class MaterialRequestConfiguration : IEntityTypeConfiguration<MaterialRequest>
{
    public void Configure(EntityTypeBuilder<MaterialRequest> builder)
    {
        builder.ToTable("material_requests");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.TaskId).HasColumnName("task_id").HasMaxLength(64).IsRequired();
        builder.HasOne<ProjectTask>().WithMany().HasForeignKey(row => row.TaskId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.RequestedByUserId).HasColumnName("requested_by_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.RequestedByUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.MaterialName).HasColumnName("material_name").HasMaxLength(180).IsRequired();
        builder.Property(row => row.Specification).HasColumnName("specification").HasMaxLength(200).IsRequired();
        builder.Property(row => row.Unit).HasColumnName("unit").HasMaxLength(32).IsRequired();
        builder.Property(row => row.RequestedQty).HasColumnName("requested_qty").HasColumnType("numeric(12,2)").HasPrecision(12, 2);
        builder.Property(row => row.NeedByDate).HasColumnName("need_by_date").HasColumnType("date");
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
        builder.Property(row => row.RequiresOwnerSelection).HasColumnName("requires_owner_selection").HasDefaultValue(false);
        builder.Property(row => row.SelectionCategory).HasColumnName("selection_category").HasMaxLength(80);
        builder.Property(row => row.LinkedDecisionId).HasColumnName("linked_decision_id").HasMaxLength(64);
        builder.HasOne<OwnerDecisionItem>().WithMany().HasForeignKey(row => row.LinkedDecisionId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.SelectionStatus).HasColumnName("selection_status").HasMaxLength(24).HasDefaultValue("NotRequired").IsRequired();
        builder.Property(row => row.SelectedOptionName).HasColumnName("selected_option_name").HasMaxLength(180);
        builder.Property(row => row.PmDecisionNotes).HasColumnName("pm_decision_notes").HasColumnType("text");
        builder.Property(row => row.LinkedClaimId).HasColumnName("linked_claim_id").HasMaxLength(64);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.ReviewedByPmUserId).HasColumnName("reviewed_by_pm_user_id").HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ReviewedByPmUserId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
    }
}
