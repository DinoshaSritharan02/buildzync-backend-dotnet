using System.Globalization;
using System.Text;
using System.Text.Json;
using BuildZync.Application.Features.CompanyVault;
using BuildZync.Domain.Modules.Administration;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BuildZync.Infrastructure.Persistence.CompanyVault;

/// <summary>
/// PostgreSQL / pgvector-backed Company AI Vault chunk store (B13 / M2-12 / AI-07).
/// Enforces strict org_id + vault_id scoping on every write and cosine similarity query.
/// </summary>
public sealed class EfVaultChunkStore(BuildZyncDbContext db) : IVaultChunkStore
{
    public const int VectorDimension = 1536;

    public async Task SaveDocumentChunksAsync(
        string orgId,
        string vaultId,
        string documentId,
        string documentVersion,
        IReadOnlyList<VaultPersistedChunk> chunks,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(orgId)
            || string.IsNullOrWhiteSpace(vaultId)
            || string.IsNullOrWhiteSpace(documentId))
        {
            return;
        }

        var existing = await db.Set<CompanyAiDocChunk>()
            .Where(c => c.OrgId == orgId && c.VaultId == vaultId && c.DocId == documentId)
            .ToListAsync(cancellationToken);
        if (existing.Count > 0)
        {
            db.Set<CompanyAiDocChunk>().RemoveRange(existing);
        }

        var now = DateTimeOffset.UtcNow;
        var rows = chunks
            .Where(c => string.Equals(c.OrgId, orgId, StringComparison.Ordinal)
                && string.Equals(c.VaultId, vaultId, StringComparison.Ordinal)
                && string.Equals(c.DocumentId, documentId, StringComparison.Ordinal))
            .OrderBy(c => c.ChunkIndex)
            .Select(c =>
            {
                var embedding = c.EmbeddingVector is { Length: VectorDimension }
                    ? c.EmbeddingVector
                    : new float[VectorDimension];
                var metadata = JsonSerializer.Serialize(new
                {
                    documentVersion = c.DocumentVersion,
                    contentHashSha256 = c.ContentHashSha256,
                    hasEmbeddingVector = c.HasEmbeddingVector
                });
                return new CompanyAiDocChunk
                {
                    Id = c.ChunkId.Length <= 64 ? c.ChunkId : c.ChunkId[..64],
                    DocId = documentId,
                    VaultId = vaultId,
                    OrgId = orgId,
                    ChunkIndex = c.ChunkIndex,
                    ChunkText = c.Text,
                    TokenCount = Math.Max(1, c.TokenCount),
                    Embedding = embedding,
                    MetadataJson = metadata,
                    CreatedAt = now,
                    EmbeddingModel = string.IsNullOrWhiteSpace(c.EmbeddingModel)
                        ? "gemini-embedding-001"
                        : c.EmbeddingModel
                };
            })
            .ToArray();

        if (rows.Length > 0)
        {
            db.Set<CompanyAiDocChunk>().AddRange(rows);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<int> IndexDocumentTextAsync(
        string orgId,
        string vaultId,
        string documentId,
        string documentVersion,
        string rawText,
        IVaultDocumentChunker chunker,
        IVaultEmbeddingProvider? embeddingProvider,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return 0;
        }

        var drafts = chunker.Chunk(rawText);
        if (drafts.Count == 0)
        {
            return 0;
        }

        var persisted = new List<VaultPersistedChunk>(drafts.Count);
        foreach (var draft in drafts)
        {
            var hasVector = false;
            float[]? vector = null;
            string? embeddingModel = null;

            if (embeddingProvider is { IsConfigured: true })
            {
                try
                {
                    var emb = await embeddingProvider.EmbedAsync(draft.ChunkText, cancellationToken);
                    if (emb.Succeeded && emb.Vector is { Length: VectorDimension })
                    {
                        hasVector = true;
                        vector = emb.Vector;
                        embeddingModel = emb.ModelKey ?? embeddingProvider.ModelKey;
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception)
                {
                    // Fall back to lexical chunk storage if embedding endpoint is transiently unavailable.
                }
            }

            persisted.Add(new VaultPersistedChunk(
                ChunkId: $"chk_{documentId}_{draft.ChunkIndex}",
                OrgId: orgId,
                VaultId: vaultId,
                DocumentId: documentId,
                DocumentVersion: documentVersion,
                ChunkIndex: draft.ChunkIndex,
                Text: draft.ChunkText,
                TokenCount: draft.TokenCount,
                ContentHashSha256: draft.ContentHashSha256,
                HasEmbeddingVector: hasVector,
                EmbeddingVector: vector,
                EmbeddingModel: embeddingModel));
        }

        await SaveDocumentChunksAsync(orgId, vaultId, documentId, documentVersion, persisted, cancellationToken);
        return persisted.Count;
    }

    public async Task<IReadOnlyList<VaultPersistedChunk>> ListChunksAsync(
        string orgId,
        string vaultId,
        IReadOnlySet<string>? documentIds,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(orgId) || string.IsNullOrWhiteSpace(vaultId))
        {
            return [];
        }

        if (documentIds is not null && documentIds.Count == 0)
        {
            return [];
        }

        var query = db.Set<CompanyAiDocChunk>()
            .AsNoTracking()
            .Where(c => c.OrgId == orgId && c.VaultId == vaultId);

        if (documentIds is not null)
        {
            query = query.Where(c => documentIds.Contains(c.DocId));
        }

        var rows = await query
            .OrderBy(c => c.DocId)
            .ThenBy(c => c.ChunkIndex)
            .Take(100)
            .ToListAsync(cancellationToken);

        return rows.Select(MapPersistedChunk).ToArray();
    }

    /// <summary>
    /// Performs strictly org- and vault-scoped pgvector HNSW cosine-distance search (&lt;=&gt;)
    /// on PostgreSQL, with deterministic in-memory cosine similarity fallback for non-Npgsql tests.
    /// </summary>
    public async Task<IReadOnlyList<VaultPersistedChunk>> SearchByCosineSimilarityAsync(
        string orgId,
        string vaultId,
        float[] queryEmbedding,
        int topK = 10,
        IReadOnlySet<string>? documentIds = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(orgId)
            || string.IsNullOrWhiteSpace(vaultId)
            || queryEmbedding is not { Length: VectorDimension })
        {
            return [];
        }

        if (documentIds is not null && documentIds.Count == 0)
        {
            return [];
        }

        var limit = Math.Clamp(topK, 1, 50);

        if (db.Database.IsNpgsql())
        {
            var vectorLiteral = FormatVectorLiteral(queryEmbedding);
            var docFilter = documentIds?.ToArray();
            var sql = docFilter is null
                ? """
                  SELECT id, doc_id, vault_id, org_id, chunk_index, chunk_text, token_count,
                         embedding, metadata, created_at, embedding_model
                  FROM company_ai_doc_chunks
                  WHERE org_id = @orgId AND vault_id = @vaultId
                  ORDER BY embedding <=> CAST(@queryVec AS vector(1536))
                  LIMIT @limit
                  """
                : """
                  SELECT id, doc_id, vault_id, org_id, chunk_index, chunk_text, token_count,
                         embedding, metadata, created_at, embedding_model
                  FROM company_ai_doc_chunks
                  WHERE org_id = @orgId AND vault_id = @vaultId AND doc_id = ANY(@docIds)
                  ORDER BY embedding <=> CAST(@queryVec AS vector(1536))
                  LIMIT @limit
                  """;

            var parameters = new List<object>
            {
                new NpgsqlParameter("orgId", orgId),
                new NpgsqlParameter("vaultId", vaultId),
                new NpgsqlParameter("queryVec", vectorLiteral),
                new NpgsqlParameter("limit", limit)
            };
            if (docFilter is not null)
            {
                parameters.Add(new NpgsqlParameter("docIds", docFilter));
            }

            var pgRows = await db.Set<CompanyAiDocChunk>()
                .FromSqlRaw(sql, parameters.ToArray())
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            return pgRows.Select(MapPersistedChunk).ToArray();
        }

        var candidates = await ListChunksAsync(orgId, vaultId, documentIds, cancellationToken);
        return candidates
            .OrderByDescending(c => CosineSimilarity(queryEmbedding, c.EmbeddingVector))
            .ThenBy(c => c.ChunkIndex)
            .Take(limit)
            .ToArray();
    }

    private static VaultPersistedChunk MapPersistedChunk(CompanyAiDocChunk row)
    {
        var docVersion = "v1";
        var hash = string.Empty;
        var hasVector = row.Embedding is { Length: VectorDimension } && row.Embedding.Any(v => v != 0f);
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(row.MetadataJson) ? "{}" : row.MetadataJson);
            if (doc.RootElement.TryGetProperty("documentVersion", out var v) && v.ValueKind == JsonValueKind.String)
                docVersion = v.GetString() ?? "v1";
            if (doc.RootElement.TryGetProperty("contentHashSha256", out var h) && h.ValueKind == JsonValueKind.String)
                hash = h.GetString() ?? string.Empty;
            if (doc.RootElement.TryGetProperty("hasEmbeddingVector", out var hv) && hv.ValueKind is JsonValueKind.True or JsonValueKind.False)
                hasVector = hv.GetBoolean();
        }
        catch (JsonException) { }

        return new VaultPersistedChunk(
            ChunkId: row.Id,
            OrgId: row.OrgId,
            VaultId: row.VaultId,
            DocumentId: row.DocId,
            DocumentVersion: docVersion,
            ChunkIndex: row.ChunkIndex,
            Text: row.ChunkText,
            TokenCount: row.TokenCount,
            ContentHashSha256: hash,
            HasEmbeddingVector: hasVector,
            EmbeddingVector: row.Embedding,
            EmbeddingModel: row.EmbeddingModel);
    }

    private static string FormatVectorLiteral(float[] vector)
    {
        var sb = new StringBuilder(vector.Length * 8 + 2);
        sb.Append('[');
        for (var i = 0; i < vector.Length; i++)
        {
            if (i > 0) sb.Append(',');
            var val = float.IsFinite(vector[i]) ? vector[i] : 0f;
            sb.Append(val.ToString("G9", CultureInfo.InvariantCulture));
        }
        sb.Append(']');
        return sb.ToString();
    }

    private static double CosineSimilarity(float[] a, float[]? b)
    {
        if (b is null || a.Length != b.Length) return -1.0;
        double dot = 0, normA = 0, normB = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * (double)b[i];
            normA += a[i] * (double)a[i];
            normB += b[i] * (double)b[i];
        }
        if (normA <= 0 || normB <= 0) return -1.0;
        return dot / (Math.Sqrt(normA) * Math.Sqrt(normB));
    }
}
