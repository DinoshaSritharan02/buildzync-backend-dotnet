using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class TaskDefectEventConfiguration : IEntityTypeConfiguration<TaskDefectEvent>
{
    public void Configure(EntityTypeBuilder<TaskDefectEvent> builder)
    {
        builder.ToTable("task_defect_events");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.TaskId).HasColumnName("task_id").HasMaxLength(64).IsRequired();
        builder.HasOne<ProjectTask>().WithMany().HasForeignKey(row => row.TaskId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.RoundNo).HasColumnName("round_no");
        builder.Property(row => row.EventType).HasColumnName("event_type").HasMaxLength(32).IsRequired();
        builder.Property(row => row.ActorUserId).HasColumnName("actor_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ActorUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.IssueNote).HasColumnName("issue_note").HasColumnType("text");
        builder.Property(row => row.RectificationTaskId).HasColumnName("rectification_task_id").HasMaxLength(64);
        builder.HasOne<ProjectTask>().WithMany().HasForeignKey(row => row.RectificationTaskId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.EvidenceFileId).HasColumnName("evidence_file_id").HasMaxLength(64);
        builder.HasOne<FileAsset>().WithMany().HasForeignKey(row => row.EvidenceFileId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }
}
