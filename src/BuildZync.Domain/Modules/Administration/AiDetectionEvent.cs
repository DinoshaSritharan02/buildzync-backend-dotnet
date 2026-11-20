namespace BuildZync.Domain.Modules.Administration;

public class AiDetectionEvent
{
    public required string Id { get; set; }

    public required string OrgId { get; set; }

    public required string ProjectId { get; set; }

    public required string JobId { get; set; }

    public string? OutputId { get; set; }

    public string? SourceChatMessageId { get; set; }

    public string? SourceDailyReportId { get; set; }

    public string? SourceTaskId { get; set; }

    public required string DetectedChangeSummary { get; set; }

    public string ImpactHintJson { get; set; } = "{}";

    public decimal? Confidence { get; set; }

    public string ReviewState { get; set; } = "NeedsPMReview";

    public string? ReviewedByUserId { get; set; }

    public DateTimeOffset? ReviewedAt { get; set; }

    public string? ReviewReason { get; set; }

    public string? LinkedVariationId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public long RowVersion { get; set; } = 1L;
}
