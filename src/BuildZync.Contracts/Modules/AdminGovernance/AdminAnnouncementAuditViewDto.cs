namespace BuildZync.Contracts.Modules.AdminGovernance;

/// <summary>Immutable Admin audit history row projection (M7-05).</summary>
public sealed record AdminAnnouncementAuditViewDto(
    Guid AuditEventId,
    string Category,
    string Action,
    Guid ActorUserId,
    Guid? SubjectId,
    int? SubjectVersion,
    string Summary,
    DateTimeOffset OccurredAtUtc);
