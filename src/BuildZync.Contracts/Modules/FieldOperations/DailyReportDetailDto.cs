namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>
/// Provisional daily report detail for PM/Supervisor. Owner uses
/// <see cref="OwnerPublishedDailyReportDto"/> instead (no internal notes/rowVersion leakage required).
/// </summary>
public sealed record DailyReportDetailDto(
    Guid ReportId,
    Guid ProjectId,
    DateOnly ReportDate,
    string Status,
    string SummaryOfWork,
    int LabourHeadcount,
    long RowVersion,
    DateTimeOffset? PublishedAt,
    string? ReturnReason);
