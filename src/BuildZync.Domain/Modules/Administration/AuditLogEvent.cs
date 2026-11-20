namespace BuildZync.Domain.Modules.Administration;

public class AuditLogEvent
{
    public required string Id { get; set; }

    public required string EntityType { get; set; }

    public required string EntityId { get; set; }

    public required string ActionType { get; set; }

    public string? ActorUserId { get; set; }

    public required string ActorRole { get; set; }

    public string? IpAddress { get; set; }

    public string? UserAgent { get; set; }

    public required string Summary { get; set; }

    public string? Rationale { get; set; }

    public string? BeforeSnapshotJson { get; set; }

    public string? AfterSnapshotJson { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    public string? ActorOrgId { get; set; }

    public string? ProjectId { get; set; }

    public string? RequestId { get; set; }
}
