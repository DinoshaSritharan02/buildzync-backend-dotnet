namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>Receipt after PM approve/publish/return on a daily report.</summary>
public sealed record DailyReportReviewReceiptDto(
    Guid ReportId,
    Guid ProjectId,
    string Status,
    long RowVersion,
    DateTimeOffset? PublishedAt,
    string EventType);
