namespace BuildZync.Domain.Modules.Execution;

public class TaskEvidence
{
    public required string Id { get; set; }

    public required string TaskId { get; set; }

    public required string ProjectId { get; set; }

    public required string FileAssetId { get; set; }

    public required string SubmittedByUserId { get; set; }

    public int EvidenceVersion { get; set; } = 1;

    public required string ReviewState { get; set; }

    public string? PublishedByPmUserId { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
