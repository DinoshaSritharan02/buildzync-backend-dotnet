namespace BuildZync.Domain.Modules.Workforce;

public class DailyReportReviewEvent
{
    public required string Id { get; set; }

    public required string ReportId { get; set; }

    public required string ActorUserId { get; set; }

    public required string EventType { get; set; }

    public string? FromStatus { get; set; }

    public required string ToStatus { get; set; }

    public string? Reason { get; set; }

    public DateTimeOffset OccurredAt { get; set; }
}
