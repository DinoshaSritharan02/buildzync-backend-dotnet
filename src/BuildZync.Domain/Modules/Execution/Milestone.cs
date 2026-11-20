namespace BuildZync.Domain.Modules.Execution;

public class Milestone
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public required string WorkPackageId { get; set; }

    public required string Title { get; set; }

    public int SequenceOrder { get; set; }

    public decimal WeightPercentage { get; set; }

    public DateOnly TargetDate { get; set; }

    public DateOnly? RevisedTargetDate { get; set; }

    public required string Status { get; set; }

    public long PlannedAmountMinorUnits { get; set; }

    public long TotalClaimableAmountMinorUnits { get; set; }

    public bool IsLocked { get; set; } = false;

    public DateTimeOffset? ApprovedByOwnerAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? BaselineLockedAt { get; set; }

    public long RowVersion { get; set; } = 1L;
}
