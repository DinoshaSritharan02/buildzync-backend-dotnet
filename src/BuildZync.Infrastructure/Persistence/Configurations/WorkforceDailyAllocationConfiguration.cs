using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Workforce;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class WorkforceDailyAllocationConfiguration : IEntityTypeConfiguration<WorkforceDailyAllocation>
{
    public void Configure(EntityTypeBuilder<WorkforceDailyAllocation> builder)
    {
        builder.ToTable("workforce_daily_allocations");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.WorkforceMemberId).HasColumnName("workforce_member_id").HasMaxLength(64).IsRequired();
        builder.HasOne<WorkforceMember>().WithMany().HasForeignKey(row => row.WorkforceMemberId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.TaskId).HasColumnName("task_id").HasMaxLength(64);
        builder.HasOne<ProjectTask>().WithMany().HasForeignKey(row => row.TaskId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.DutyDate).HasColumnName("duty_date").HasColumnType("date");
        builder.Property(row => row.ShiftType).HasColumnName("shift_type").HasMaxLength(24).IsRequired();
        builder.Property(row => row.AllocatedBySupervisorId).HasColumnName("allocated_by_supervisor_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.AllocatedBySupervisorId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }
}
