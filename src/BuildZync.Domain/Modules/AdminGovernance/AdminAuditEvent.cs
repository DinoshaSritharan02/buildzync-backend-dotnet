namespace BuildZync.Domain.Modules.AdminGovernance;

/// <summary>
/// Immutable Admin governance audit event (M7-05).
/// Append-only; history views never mutate prior rows.
/// </summary>
public sealed record AdminAuditEvent(
    Guid Id,
    AdminAuditCategory Category,
    string Action,
    Guid ActorUserId,
    Guid? SubjectId,
    int? SubjectVersion,
    string Summary,
    DateTimeOffset OccurredAt);
