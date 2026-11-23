namespace BuildZync.Domain.Modules.HandoverReviews;

/// <summary>Immutable handover lifecycle event (DB v3.2 T78).</summary>
public sealed record HandoverEvent(
    Guid Id,
    Guid HandoverId,
    Guid ProjectId,
    HandoverEventType EventType,
    Guid ActorUserId,
    string? Reason,
    Guid? EvidenceFileId,
    int PackageVersion,
    DateTimeOffset OccurredAt);
