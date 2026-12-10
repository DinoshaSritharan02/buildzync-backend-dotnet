namespace BuildZync.Domain.Modules.Execution;

public class TaskDefectEvent
{
    public required string Id { get; set; }

    public required string TaskId { get; set; }

    public required string ProjectId { get; set; }

    public int RoundNo { get; set; }

    public required string EventType { get; set; }

    public required string ActorUserId { get; set; }

    public string? IssueNote { get; set; }

    public string? RectificationTaskId { get; set; }

    public string? EvidenceFileId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
