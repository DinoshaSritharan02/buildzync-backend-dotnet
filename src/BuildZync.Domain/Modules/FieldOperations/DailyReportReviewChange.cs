namespace BuildZync.Domain.Modules.FieldOperations;

public sealed record DailyReportReviewChange(
    DailySiteReport Report,
    DailyReportReviewEvent AuditEvent);
