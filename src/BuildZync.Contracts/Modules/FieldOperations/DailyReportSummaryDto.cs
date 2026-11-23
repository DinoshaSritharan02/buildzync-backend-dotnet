namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>Provisional daily report summary. Owner must never see unpublished drafts.</summary>
public sealed record DailyReportSummaryDto(
    Guid ReportId,
    Guid ProjectId,
    string ReviewStatus,
    bool PublishedToOwner,
    DateOnly ReportDate);
