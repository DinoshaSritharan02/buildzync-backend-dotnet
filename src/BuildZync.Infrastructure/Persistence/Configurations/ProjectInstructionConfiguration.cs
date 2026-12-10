using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class ProjectInstructionConfiguration : IEntityTypeConfiguration<ProjectInstruction>
{
    public void Configure(EntityTypeBuilder<ProjectInstruction> builder)
    {
        builder.ToTable("project_instructions");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.TaskId).HasColumnName("task_id").HasMaxLength(64);
        builder.HasOne<ProjectTask>().WithMany().HasForeignKey(row => row.TaskId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.IssuedByPmUserId).HasColumnName("issued_by_pm_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.IssuedByPmUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.AssignedToUserId).HasColumnName("assigned_to_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.AssignedToUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.InstructionText).HasColumnName("instruction_text").HasColumnType("text").IsRequired();
        builder.Property(row => row.VersionNo).HasColumnName("version_no").HasDefaultValue(1);
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(24).IsRequired();
        builder.Property(row => row.AcknowledgedAt).HasColumnName("acknowledged_at").HasColumnType("timestamptz");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }
}
