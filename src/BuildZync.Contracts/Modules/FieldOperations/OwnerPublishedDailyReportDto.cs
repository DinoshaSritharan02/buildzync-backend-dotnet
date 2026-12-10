namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>Owner published-only daily report projection (M5-04).</summary>
public sealed record OwnerPublishedDailyReportDto(
    Guid ReportId,
    Guid ProjectId,
    DateOnly ReportDate,
    string SummaryOfWork,
    int LabourHeadcount,
    DateTimeOffset PublishedAt);
