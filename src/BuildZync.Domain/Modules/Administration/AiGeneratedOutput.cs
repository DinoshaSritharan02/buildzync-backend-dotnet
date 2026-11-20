namespace BuildZync.Domain.Modules.Administration;

public class AiGeneratedOutput
{
    public required string Id { get; set; }

    public required string JobId { get; set; }

    public string? OrgId { get; set; }

    public string? ProjectId { get; set; }

    public required string RequestedByUserId { get; set; }

    public required string FeatureCode { get; set; }

    public string? SourceEntityType { get; set; }

    public string? SourceEntityId { get; set; }

    public required string OutputKind { get; set; }

    public required string OutputJson { get; set; }

    public string? SummaryText { get; set; }

    public required string ModelId { get; set; }

    public required string PromptVersion { get; set; }

    public required string OutputSchemaVersion { get; set; }

    public string ReviewState { get; set; } = "PendingReview";

    public bool ReviewRequired { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ReviewedAt { get; set; }

    public long RowVersion { get; set; } = 1L;
}
