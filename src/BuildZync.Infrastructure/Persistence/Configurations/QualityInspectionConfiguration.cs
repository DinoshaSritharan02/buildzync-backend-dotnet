using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class QualityInspectionConfiguration : IEntityTypeConfiguration<QualityInspection>
{
    public void Configure(EntityTypeBuilder<QualityInspection> builder)
    {
        builder.ToTable("quality_inspections");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.TaskId).HasColumnName("task_id").HasMaxLength(64);
        builder.HasOne<ProjectTask>().WithMany().HasForeignKey(row => row.TaskId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.MilestoneId).HasColumnName("milestone_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Milestone>().WithMany().HasForeignKey(row => row.MilestoneId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.InspectorUserId).HasColumnName("inspector_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.InspectorUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.InspectionType).HasColumnName("inspection_type").HasMaxLength(64).IsRequired();
        builder.Property(row => row.InspectionDate).HasColumnName("inspection_date").HasColumnType("date");
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(24).IsRequired();
        builder.Property(row => row.ChecklistResults).HasColumnName("checklist_results").HasColumnType("jsonb").IsRequired();
        builder.Property(row => row.Remarks).HasColumnName("remarks").HasColumnType("text");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }
}
