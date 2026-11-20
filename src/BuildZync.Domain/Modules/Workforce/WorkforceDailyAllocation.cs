namespace BuildZync.Domain.Modules.Workforce;

public class WorkforceDailyAllocation
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public required string WorkforceMemberId { get; set; }

    public string? TaskId { get; set; }

    public DateOnly DutyDate { get; set; }

    public required string ShiftType { get; set; }

    public required string AllocatedBySupervisorId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
