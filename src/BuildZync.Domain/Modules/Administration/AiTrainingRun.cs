namespace BuildZync.Domain.Modules.Administration;

public class AiTrainingRun
{
    public required string Id { get; set; }

    public required string DatasetSnapshotId { get; set; }

    public string? OrgId { get; set; }

    public required string FeatureCode { get; set; }

    public string TrainingFramework { get; set; } = "ML.NET";

    public required string AlgorithmName { get; set; }

    public string HyperparametersJson { get; set; } = "{}";

    public required string StartedByUserId { get; set; }

    public required string Status { get; set; }

    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public string MetricsJson { get; set; } = "{}";

    public required string EvaluationProtocolVersion { get; set; }

    public string? ArtifactFileId { get; set; }

    public string? ErrorCode { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
