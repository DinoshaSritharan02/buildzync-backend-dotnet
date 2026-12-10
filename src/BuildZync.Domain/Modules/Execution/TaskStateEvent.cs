namespace BuildZync.Domain.Modules.Execution;

public class TaskStateEvent
{
    public required string Id { get; set; }

    public required string TaskId { get; set; }

    public required string ProjectId { get; set; }

    public required string EventType { get; set; }

    public string? FromState { get; set; }

    public required string ToState { get; set; }

    public required string ActorUserId { get; set; }

    public string? Reason { get; set; }

    public DateTimeOffset OccurredAt { get; set; }
}
