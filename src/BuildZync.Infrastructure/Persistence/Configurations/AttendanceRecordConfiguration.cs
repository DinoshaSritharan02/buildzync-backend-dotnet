using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Workforce;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class AttendanceRecordConfiguration : IEntityTypeConfiguration<AttendanceRecord>
{
    public void Configure(EntityTypeBuilder<AttendanceRecord> builder)
    {
        builder.ToTable("attendance_records");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.WorkforceMemberId).HasColumnName("workforce_member_id").HasMaxLength(64).IsRequired();
        builder.HasOne<WorkforceMember>().WithMany().HasForeignKey(row => row.WorkforceMemberId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.Date).HasColumnName("date").HasColumnType("date");
        builder.Property(row => row.ShiftType).HasColumnName("shift_type").HasMaxLength(24).HasDefaultValue("Day").IsRequired();
        builder.Property(row => row.CheckInTime).HasColumnName("check_in_time").HasColumnType("time");
        builder.Property(row => row.CheckOutTime).HasColumnName("check_out_time").HasColumnType("time");
        builder.Property(row => row.HoursWorked).HasColumnName("hours_worked").HasColumnType("numeric(4,2)").HasPrecision(4, 2).HasDefaultValue(8.00m);
        builder.Property(row => row.IsPresent).HasColumnName("is_present").HasDefaultValue(true);
        builder.Property(row => row.SupervisorUserId).HasColumnName("supervisor_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.SupervisorUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.VerificationStatus).HasColumnName("verification_status").HasMaxLength(24).HasDefaultValue("PendingPM").IsRequired();
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        builder.Property(row => row.CorrectionReason).HasColumnName("correction_reason").HasColumnType("text");
        builder.Property(row => row.MilestoneId).HasColumnName("milestone_id").HasMaxLength(64);
        builder.Property(row => row.TaskId).HasColumnName("task_id").HasMaxLength(64);
        builder.Property(row => row.OvertimeHours).HasColumnName("overtime_hours").HasColumnType("numeric(4,2)").HasPrecision(4, 2).HasDefaultValue(0.00m);
        builder.Property(row => row.PayrollExpenseId).HasColumnName("payroll_expense_id").HasMaxLength(64);
        builder.Property(row => row.SettledByUserId).HasColumnName("settled_by_user_id").HasMaxLength(64);
        builder.Property(row => row.PayrollSettledAt).HasColumnName("payroll_settled_at").HasColumnType("timestamptz");
        builder.HasIndex(row => new { row.ProjectId, row.WorkforceMemberId, row.Date, row.ShiftType }).IsUnique();
        builder.HasIndex(row => new { row.ProjectId, row.PayrollSettledAt });
    }
}
