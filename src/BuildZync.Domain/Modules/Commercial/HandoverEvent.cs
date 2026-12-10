namespace BuildZync.Domain.Modules.Commercial;

public class HandoverEvent
{
    public required string Id { get; set; }

    public required string HandoverId { get; set; }

    public required string ProjectId { get; set; }

    public required string EventType { get; set; }

    public required string ActorUserId { get; set; }

    public string? Reason { get; set; }

    public string? EvidenceFileId { get; set; }

    public DateTimeOffset OccurredAt { get; set; }
}
