using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class ProjectTaskConfiguration : IEntityTypeConfiguration<ProjectTask>
{
    public void Configure(EntityTypeBuilder<ProjectTask> builder)
    {
        builder.ToTable("project_tasks");

        builder.HasKey(row => row.Id);
        builder.HasAlternateKey(row => new { row.ProjectId, row.Id });

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.MilestoneId).HasColumnName("milestone_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Milestone>().WithMany().HasForeignKey(row => row.MilestoneId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.WorkPackageId).HasColumnName("work_package_id").HasMaxLength(64).IsRequired();
        builder.HasOne<WorkPackage>().WithMany().HasForeignKey(row => row.WorkPackageId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.TaskCode).HasColumnName("task_code").HasMaxLength(32).IsRequired();
        builder.Property(row => row.Title).HasColumnName("title").HasMaxLength(180).IsRequired();
        builder.Property(row => row.Description).HasColumnName("description").HasColumnType("text");
        builder.Property(row => row.AssignedToUserId).HasColumnName("assigned_to_user_id").HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.AssignedToUserId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
        builder.Property(row => row.Priority).HasColumnName("priority").HasMaxLength(16).HasDefaultValue("Medium").IsRequired();
        builder.Property(row => row.PlannedStartDate).HasColumnName("planned_start_date").HasColumnType("date");
        builder.Property(row => row.PlannedEndDate).HasColumnName("planned_end_date").HasColumnType("date");
        builder.Property(row => row.ActualStartDate).HasColumnName("actual_start_date").HasColumnType("date");
        builder.Property(row => row.ActualEndDate).HasColumnName("actual_end_date").HasColumnType("date");
        builder.Property(row => row.CompletionPct).HasColumnName("completion_pct").HasDefaultValue(0);
        builder.Property(row => row.SupervisorSignedOff).HasColumnName("supervisor_signed_off").HasDefaultValue(false);
        builder.Property(row => row.SupervisorSignedOffAt).HasColumnName("supervisor_signed_off_at").HasColumnType("timestamptz");
        builder.Property(row => row.EvidencePhotos).HasColumnName("evidence_photos").HasColumnType("jsonb").IsRequired();
        builder.Property(row => row.OwnerIssueStatus).HasColumnName("owner_issue_status").HasMaxLength(24).HasDefaultValue("None").IsRequired();
        builder.Property(row => row.OwnerIssueNote).HasColumnName("owner_issue_note").HasColumnType("text");
        builder.Property(row => row.OwnerIssueFlaggedAt).HasColumnName("owner_issue_flagged_at").HasColumnType("timestamptz");
        builder.Property(row => row.RectificationSubtaskId).HasColumnName("rectification_subtask_id").HasMaxLength(64);
        builder.HasOne<ProjectTask>().WithMany().HasForeignKey(row => row.RectificationSubtaskId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OwnerAccepted).HasColumnName("owner_accepted").HasDefaultValue(false);
        builder.Property(row => row.OwnerAcceptedAt).HasColumnName("owner_accepted_at").HasColumnType("timestamptz");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        builder.Property(row => row.PublishedToOwner).HasColumnName("published_to_owner").HasDefaultValue(false);
        builder.Property(row => row.PublishedByPmUserId).HasColumnName("published_by_pm_user_id").HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.PublishedByPmUserId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.PublishedAt).HasColumnName("published_at").HasColumnType("timestamptz");
        builder.Property(row => row.OwnerViewedAt).HasColumnName("owner_viewed_at").HasColumnType("timestamptz");
        builder.Property(row => row.RowVersion).HasColumnName("row_version").HasColumnType("bigint").HasDefaultValue(1L).IsConcurrencyToken();
    }
}
