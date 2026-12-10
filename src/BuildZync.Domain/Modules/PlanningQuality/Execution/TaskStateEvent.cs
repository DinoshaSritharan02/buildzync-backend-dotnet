namespace BuildZync.Domain.Modules.PlanningQuality.Execution;

/// <summary>Append-only audit row (DB v3.2 T63). Auth-independent domain event — actor is an opaque user id.</summary>
public sealed record TaskStateEvent(
    Guid Id,
    Guid TaskId,
    Guid ProjectId,
    TaskStateEventType EventType,
    ProjectTaskStatus? FromState,
    ProjectTaskStatus ToState,
    Guid ActorUserId,
    string? Reason,
    DateTimeOffset OccurredAt,
    int? CompletionPct = null,
    Guid? AssignedToUserId = null);
