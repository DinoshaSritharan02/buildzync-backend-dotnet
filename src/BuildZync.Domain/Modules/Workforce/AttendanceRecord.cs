namespace BuildZync.Domain.Modules.Workforce;

public class AttendanceRecord
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public required string WorkforceMemberId { get; set; }

    public DateOnly Date { get; set; }

    public string ShiftType { get; set; } = "Day";

    public TimeOnly? CheckInTime { get; set; }

    public TimeOnly? CheckOutTime { get; set; }

    public decimal HoursWorked { get; set; } = 8.00m;

    public bool IsPresent { get; set; } = true;

    public required string SupervisorUserId { get; set; }

    public string VerificationStatus { get; set; } = "PendingPM";

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public string? CorrectionReason { get; set; }

    public string? MilestoneId { get; set; }

    public string? TaskId { get; set; }

    public decimal OvertimeHours { get; set; } = 0.00m;

    public string? PayrollExpenseId { get; set; }

    public string? SettledByUserId { get; set; }

    public DateTimeOffset? PayrollSettledAt { get; set; }
}
