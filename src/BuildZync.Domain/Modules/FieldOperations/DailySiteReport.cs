namespace BuildZync.Domain.Modules.FieldOperations;

/// <summary>
/// Daily site journal (DB v3.2 T27).
/// M5-01: Draft → Submitted. M5-03: PM review/return/publish (Reviewed ≠ Published).
/// </summary>
public sealed record DailySiteReport(
    Guid Id,
    Guid ProjectId,
    DateOnly ReportDate,
    Guid SiteSupervisorUserId,
    DailyReportStatus Status,
    WeatherCondition WeatherCondition,
    string SummaryOfWork,
    int LabourHeadcount,
    int VersionNo,
    DateTimeOffset CreatedAt,
    string? MachineryOnSite = null,
    string? DeliveriesReceived = null,
    string? DelaysOrStoppages = null,
    string? SafetyIncidents = null,
    DateTimeOffset? SubmittedAt = null,
    long RowVersion = 1,
    Guid? ReviewedByPmUserId = null,
    DateTimeOffset? ReviewedAt = null,
    Guid? PublishedByPmUserId = null,
    DateTimeOffset? PublishedAt = null,
    string? ReturnReason = null);
