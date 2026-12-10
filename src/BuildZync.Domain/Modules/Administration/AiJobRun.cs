namespace BuildZync.Domain.Modules.Administration;

public class AiJobRun
{
    public required string Id { get; set; }

    public string? OrgId { get; set; }

    public string? ProjectId { get; set; }

    public required string RequestedByUserId { get; set; }

    public required string JobKind { get; set; }

    public string? ConfigId { get; set; }

    public string? PromptVersion { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public required string ModelId { get; set; }

    public required string Status { get; set; }

    public string? SourceEntityType { get; set; }

    public string? SourceEntityId { get; set; }

    public string? OutputFileId { get; set; }

    public string UsageJson { get; set; } = "{}";

    public string? ErrorCode { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
