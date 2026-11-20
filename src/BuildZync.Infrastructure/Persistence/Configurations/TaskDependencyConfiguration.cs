using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class TaskDependencyConfiguration : IEntityTypeConfiguration<TaskDependency>
{
    public void Configure(EntityTypeBuilder<TaskDependency> builder)
    {
        builder.ToTable("task_dependencies", table =>
        {
            table.HasCheckConstraint("ck_task_dependency_not_self", "task_id <> depends_on_task_id");
        });

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.TaskId).HasColumnName("task_id").HasMaxLength(64).IsRequired();
        builder.HasOne<ProjectTask>().WithMany().HasForeignKey(row => row.TaskId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.DependsOnTaskId).HasColumnName("depends_on_task_id").HasMaxLength(64).IsRequired();
        builder.HasOne<ProjectTask>().WithMany().HasForeignKey(row => row.DependsOnTaskId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.DependencyType).HasColumnName("dependency_type").HasMaxLength(24).HasDefaultValue("FinishStart").IsRequired();
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.HasIndex(row => new { row.TaskId, row.DependsOnTaskId }).IsUnique();
    }
}
