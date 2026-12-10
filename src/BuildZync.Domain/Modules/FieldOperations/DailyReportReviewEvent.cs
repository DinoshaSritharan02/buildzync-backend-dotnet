namespace BuildZync.Domain.Modules.FieldOperations;

/// <summary>Append-only review/publication history (DB v3.2 T66).</summary>
public sealed record DailyReportReviewEvent(
    Guid Id,
    Guid ReportId,
    Guid ActorUserId,
    DailyReportReviewEventType EventType,
    DailyReportStatus? FromStatus,
    DailyReportStatus ToStatus,
    DateTimeOffset OccurredAt,
    string? Reason = null,
    int VersionNo = 1);
