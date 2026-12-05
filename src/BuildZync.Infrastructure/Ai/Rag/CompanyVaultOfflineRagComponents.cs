using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using BuildZync.Application.Features.CompanyVault;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Advisory;

namespace BuildZync.Infrastructure.Ai.Rag;

/// <summary>
/// Deterministic offline plain-text / CSV / markdown extractor. Fails closed for binary
/// PDF / XLS inputs until a reviewed OCR/PDF parser is configured (M2-12).
/// </summary>
public sealed class PlainTextVaultExtractor : IVaultTextExtractor
{
    public const int MaxRawBytes = 2 * 1024 * 1024; // 2 MiB bounded offline extraction

    public Task<VaultExtractionResult> ExtractTextAsync(
        ReadOnlyMemory<byte> rawBytes,
        string mimeType,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (rawBytes.Length == 0)
        {
            return Task.FromResult(new VaultExtractionResult(
                VaultExtractionStatus.EmptyContent, null, "Uploaded document is empty."));
        }

        if (rawBytes.Length > MaxRawBytes)
        {
            return Task.FromResult(new VaultExtractionResult(
                VaultExtractionStatus.TooLarge, null, $"Document exceeds {MaxRawBytes} bytes limit."));
        }

        var normalizedMime = (mimeType ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedMime is not ("text/plain" or "text/csv" or "text/markdown"))
        {
            return Task.FromResult(new VaultExtractionResult(
                VaultExtractionStatus.UnsupportedMimeType,
                null,
                $"Binary or unconfigured MIME type '{mimeType}' requires configured PDF/OCR extraction."));
        }

        var decoded = Encoding.UTF8.GetString(rawBytes.Span).Replace("\0", string.Empty, StringComparison.Ordinal).Trim();
        if (string.IsNullOrWhiteSpace(decoded))
        {
            return Task.FromResult(new VaultExtractionResult(
                VaultExtractionStatus.EmptyContent, null, "Extracted text is blank."));
        }

        return Task.FromResult(new VaultExtractionResult(VaultExtractionStatus.Succeeded, decoded, null));
    }
}

/// <summary>
/// Deterministic character/paragraph chunker preserving line/heading boundaries with bounded overlap
/// and SHA-256 content fingerprints (M2-12).
/// </summary>
public sealed class DeterministicMarkdownChunker : IVaultDocumentChunker
{
    public IReadOnlyList<VaultDocumentChunkDraft> Chunk(
        string text,
        int maxChunkChars = 800,
        int overlapChars = 100)
    {
        if (string.IsNullOrWhiteSpace(text) || maxChunkChars < 50)
        {
            return [];
        }

        var boundedOverlap = Math.Clamp(overlapChars, 0, maxChunkChars / 2);
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        var results = new List<VaultDocumentChunkDraft>();
        var cursor = 0;
        var index = 0;

        while (cursor < normalized.Length)
        {
            var remaining = normalized.Length - cursor;
            var take = Math.Min(maxChunkChars, remaining);
            if (take == maxChunkChars && cursor + take < normalized.Length)
            {
                var breakAt = normalized.LastIndexOf('\n', cursor + take - 1, Math.Min(take, maxChunkChars / 2));
                if (breakAt <= cursor)
                {
                    breakAt = normalized.LastIndexOf(' ', cursor + take - 1, Math.Min(take, maxChunkChars / 4));
                }

                if (breakAt > cursor)
                {
                    take = breakAt - cursor + 1;
                }
            }

            var slice = normalized.Substring(cursor, take).Trim();
            if (AdvisorySafety.TryOwnerText(slice, out var safeText, out _) && !string.IsNullOrWhiteSpace(safeText))
            {
                var tokenCount = safeText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
                var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(safeText))).ToLowerInvariant();
                results.Add(new VaultDocumentChunkDraft(index++, safeText, tokenCount, hash));
            }

            if (cursor + take >= normalized.Length)
            {
                break;
            }

            cursor += Math.Max(1, take - boundedOverlap);
        }

        return results;
    }
}

/// <summary>
/// Fail-closed embedding provider boundary until BuildZync:Ai:EmbeddingEndpoint + ApiKey and B13 vector schema are approved.
/// </summary>
public sealed class UnconfiguredVaultEmbeddingProvider(int expectedDimension = 1536, string modelKey = "text-embedding-3-small") : IVaultEmbeddingProvider
{
    public bool IsConfigured => false;

    public int ExpectedDimension => expectedDimension;

    public string ModelKey => modelKey;

    public Task<VaultEmbeddingResult> EmbedAsync(string text, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _ = text;
        return Task.FromResult(VaultEmbeddingResult.Unavailable(ModelKey));
    }
}

/// <summary>
/// Strictly org- and vault-scoped offline chunk store used in tests and pre-pgvector stages.
/// </summary>
public sealed class InMemoryVaultChunkStore : IVaultChunkStore
{
    private readonly ConcurrentDictionary<string, List<VaultPersistedChunk>> _byDocKey = new(StringComparer.Ordinal);

    public Task SaveDocumentChunksAsync(
        string orgId,
        string vaultId,
        string documentId,
        string documentVersion,
        IReadOnlyList<VaultPersistedChunk> chunks,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var filtered = chunks
            .Where(c => string.Equals(c.OrgId, orgId, StringComparison.Ordinal)
                && string.Equals(c.VaultId, vaultId, StringComparison.Ordinal)
                && string.Equals(c.DocumentId, documentId, StringComparison.Ordinal)
                && string.Equals(c.DocumentVersion, documentVersion, StringComparison.Ordinal))
            .OrderBy(c => c.ChunkIndex)
            .ToList();
        _byDocKey[$"{orgId}|{vaultId}|{documentId}"] = filtered;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<VaultPersistedChunk>> ListChunksAsync(
        string orgId,
        string vaultId,
        IReadOnlySet<string>? documentIds,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(orgId) || string.IsNullOrWhiteSpace(vaultId))
        {
            return Task.FromResult<IReadOnlyList<VaultPersistedChunk>>([]);
        }

        var chunks = _byDocKey
            .Where(kv => kv.Key.StartsWith($"{orgId}|{vaultId}|", StringComparison.Ordinal))
            .SelectMany(kv => kv.Value)
            .Where(c => string.Equals(c.OrgId, orgId, StringComparison.Ordinal)
                && string.Equals(c.VaultId, vaultId, StringComparison.Ordinal)
                && (documentIds is null || documentIds.Contains(c.DocumentId)))
            .OrderBy(c => c.DocumentId, StringComparer.Ordinal)
            .ThenBy(c => c.ChunkIndex)
            .ToList();

        return Task.FromResult<IReadOnlyList<VaultPersistedChunk>>(chunks);
    }
}

/// <summary>
/// Adapter bridging <see cref="IVaultChunkStore"/> to <see cref="IVaultChunkRetriever"/>
/// with strict tenant isolation before vector/B13 rollout.
/// </summary>
public sealed class StoreBackedVaultChunkRetriever(IVaultChunkStore store) : IVaultChunkRetriever
{
    public string Mode => "offline-chunk-store-lexical";

    public async Task<VaultRetrievalBatch> RetrieveAsync(
        VaultRetrievalScope scope,
        CancellationToken cancellationToken)
    {
        var rows = await store.ListChunksAsync(scope.OrgId, scope.VaultId, scope.DocumentIds, cancellationToken);
        var mapped = rows
            .Select(r => new VaultChunkEvidence(
                r.ChunkId,
                r.DocumentId,
                r.VaultId,
                r.OrgId,
                r.ChunkIndex,
                r.Text,
                r.DocumentVersion))
            .ToArray();

        return new VaultRetrievalBatch(scope.OrgId, mapped, Mode);
    }
}
