namespace BuildZync.Domain.Modules.FieldOperations;

/// <summary>DB v3.2 T66 <c>daily_report_review_events.event_type</c>.</summary>
public enum DailyReportReviewEventType
{
    Submitted = 0,
    BeginReview = 1,
    Returned = 2,
    Reviewed = 3,
    Published = 4,
    Withdrawn = 5
}
