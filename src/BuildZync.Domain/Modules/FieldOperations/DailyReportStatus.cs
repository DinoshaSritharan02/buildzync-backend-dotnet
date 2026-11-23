namespace BuildZync.Domain.Modules.FieldOperations;

/// <summary>DB v3.2 T27 <c>daily_site_reports.status</c> (M5-01 focuses on Draft → Submitted).</summary>
public enum DailyReportStatus
{
    Draft = 0,
    Submitted = 1,
    UnderReview = 2,
    Returned = 3,
    Reviewed = 4,
    Published = 5,
    Withdrawn = 6
}
