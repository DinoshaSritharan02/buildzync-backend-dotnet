namespace BuildZync.Domain.Modules.Administration;

public class CompanyAiKnowledgeDoc
{
    public required string Id { get; set; }

    public required string VaultId { get; set; }

    public required string OrgId { get; set; }

    public required string DocumentTitle { get; set; }

    public string? FileUrl { get; set; }

    public long FileSizeBytes { get; set; }

    public required string MimeType { get; set; }

    public required string DocType { get; set; }

    public required string Status { get; set; }

    public string? ErrorMessage { get; set; }

    public int ChunkCount { get; set; } = 0;

    public required string UploadedByUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string? FileAssetId { get; set; }
}
