namespace BuildZync.Domain.Modules.Administration;

/// <summary>
/// Vector-indexed text chunk for an approved company knowledge document (B13 / M0-03 / M2-12).
/// </summary>
public class CompanyAiDocChunk
{
    public required string Id { get; set; }

    public required string DocId { get; set; }

    public required string VaultId { get; set; }

    public required string OrgId { get; set; }

    public int ChunkIndex { get; set; }

    public required string ChunkText { get; set; }

    public int TokenCount { get; set; }

    public float[] Embedding { get; set; } = [];

    public string MetadataJson { get; set; } = "{}";

    public DateTimeOffset CreatedAt { get; set; }

    public required string EmbeddingModel { get; set; }
}
