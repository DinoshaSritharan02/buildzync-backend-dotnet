using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class TaskStateEventConfiguration : IEntityTypeConfiguration<TaskStateEvent>
{
    public void Configure(EntityTypeBuilder<TaskStateEvent> builder)
    {
        builder.ToTable("task_state_events");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.TaskId).HasColumnName("task_id").HasMaxLength(64).IsRequired();
        builder.HasOne<ProjectTask>().WithMany().HasForeignKey(row => row.TaskId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.EventType).HasColumnName("event_type").HasMaxLength(48).IsRequired();
        builder.Property(row => row.FromState).HasColumnName("from_state").HasMaxLength(32);
        builder.Property(row => row.ToState).HasColumnName("to_state").HasMaxLength(32).IsRequired();
        builder.Property(row => row.ActorUserId).HasColumnName("actor_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ActorUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.Reason).HasColumnName("reason").HasColumnType("text");
        builder.Property(row => row.OccurredAt).HasColumnName("occurred_at").HasColumnType("timestamptz");
    }
}
