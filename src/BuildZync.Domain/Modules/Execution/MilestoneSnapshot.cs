namespace BuildZync.Domain.Modules.Execution;

public class MilestoneSnapshot
{
    public required string Id { get; set; }

    public required string MilestoneId { get; set; }

    public required string SnapshotType { get; set; }

    public required string RecordedByUserId { get; set; }

    public required string SnapshotData { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
