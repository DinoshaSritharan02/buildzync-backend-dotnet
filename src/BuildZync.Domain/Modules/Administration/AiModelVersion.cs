namespace BuildZync.Domain.Modules.Administration;

public class AiModelVersion
{
    public required string Id { get; set; }

    public required string TrainingRunId { get; set; }

    public string? OrgId { get; set; }

    public required string ModelKey { get; set; }

    public required string ModelVersion { get; set; }

    public required string ArtifactFileId { get; set; }

    public required string ArtifactSha256 { get; set; }

    public required string FeatureSchemaVersion { get; set; }

    public required string EvaluationSummaryJson { get; set; }

    public string Status { get; set; } = "Candidate";

    public string? ApprovedByUserId { get; set; }

    public DateTimeOffset? ApprovedAt { get; set; }

    public DateTimeOffset? DeployedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
