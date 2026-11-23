namespace BuildZync.Domain.Modules.PlanningQuality.Quality;

/// <summary>Append-only task-linked defect chronology (DB v3.2 T64). Not a standalone snag module.</summary>
public sealed record TaskDefectEvent(
    Guid Id,
    Guid TaskId,
    Guid ProjectId,
    int RoundNo,
    TaskDefectEventType EventType,
    Guid ActorUserId,
    DateTimeOffset CreatedAt,
    string? IssueNote = null,
    Guid? RectificationTaskId = null,
    Guid? EvidenceFileId = null);
