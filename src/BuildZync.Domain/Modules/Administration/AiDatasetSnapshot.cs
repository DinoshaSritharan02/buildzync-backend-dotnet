namespace BuildZync.Domain.Modules.Administration;

public class AiDatasetSnapshot
{
    public required string Id { get; set; }

    public string? OrgId { get; set; }

    public required string DatasetKind { get; set; }

    public required string SourceManifestJson { get; set; }

    public required string FeatureSchemaVersion { get; set; }

    public int RecordCount { get; set; }

    public required string LabelDefinition { get; set; }

    public required string ConsentPolicyRef { get; set; }

    public required string ManifestSha256 { get; set; }

    public required string Status { get; set; }

    public required string CreatedByUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? RetentionUntil { get; set; }
}
