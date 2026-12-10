using BuildZync.Application.Features.PrivateInvitations;
using BuildZync.Application.Identity;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Advisory;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;

namespace BuildZync.Application.Features.CompanyVault;

public enum VaultExtractionStatus
{
    Succeeded,
    UnsupportedMimeType,
    EmptyContent,
    TooLarge,
    Failed
}

public sealed record VaultExtractionResult(
    VaultExtractionStatus Status,
    string? ExtractedText,
    string? FailureReason)
{
    public bool Succeeded => Status == VaultExtractionStatus.Succeeded && !string.IsNullOrWhiteSpace(ExtractedText);
}

public sealed record VaultDocumentChunkDraft(
    int ChunkIndex,
    string ChunkText,
    int TokenCount,
    string ContentHashSha256);

public enum EmbeddingProviderStatus
{
    Succeeded,
    Unavailable,
    TimedOut,
    Failed,
    DimensionMismatch
}

public sealed record VaultEmbeddingResult(
    EmbeddingProviderStatus Status,
    float[]? Vector,
    string? ModelKey,
    string? FailureReason)
{
    public bool Succeeded => Status == EmbeddingProviderStatus.Succeeded && Vector is not null;

    public static VaultEmbeddingResult Unavailable(string modelKey) =>
        new(EmbeddingProviderStatus.Unavailable, null, modelKey, "Embedding provider is not configured.");
}

public sealed record VaultPersistedChunk(
    string ChunkId,
    string OrgId,
    string VaultId,
    string DocumentId,
    string DocumentVersion,
    int ChunkIndex,
    string Text,
    int TokenCount,
    string ContentHashSha256,
    bool HasEmbeddingVector,
    float[]? EmbeddingVector = null,
    string? EmbeddingModel = null);

public interface IVaultTextExtractor
{
    Task<VaultExtractionResult> ExtractTextAsync(
        ReadOnlyMemory<byte> rawBytes,
        string mimeType,
        CancellationToken cancellationToken = default);
}

public interface IVaultDocumentChunker
{
    IReadOnlyList<VaultDocumentChunkDraft> Chunk(
        string text,
        int maxChunkChars = 800,
        int overlapChars = 100);
}

public interface IVaultEmbeddingProvider
{
    bool IsConfigured { get; }

    int ExpectedDimension { get; }

    string ModelKey { get; }

    Task<VaultEmbeddingResult> EmbedAsync(
        string text,
        CancellationToken cancellationToken = default);
}

public interface IVaultChunkStore
{
    Task SaveDocumentChunksAsync(
        string orgId,
        string vaultId,
        string documentId,
        string documentVersion,
        IReadOnlyList<VaultPersistedChunk> chunks,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<VaultPersistedChunk>> ListChunksAsync(
        string orgId,
        string vaultId,
        IReadOnlySet<string>? documentIds,
        CancellationToken cancellationToken = default);
}

public sealed record VaultPipelineIngestionOutcome(
    bool Succeeded,
    string? Failure,
    string Message,
    string? DocumentId,
    string? DocumentStatus,
    int ChunkCount,
    bool EmbeddingsGenerated,
    IReadOnlyList<string> Limitations)
{
    public static VaultPipelineIngestionOutcome Fail(string failure, string message) =>
        new(false, failure, message, null, null, 0, false, []);
}

/// <summary>
/// Production-candidate offline Company AI Vault ingestion orchestrator (M2-12 / AI 07).
/// Validates PM membership, active ContractorPrivate asset ownership, extraction, deterministic
/// chunking, optional fail-closed embedding, and tenant-scoped persistence without auto-approving pgvector.
/// </summary>
public sealed class CompanyVaultIngestionOrchestrator(
    ICompanyVaultStore store,
    IVaultTextExtractor extractor,
    IVaultDocumentChunker chunker,
    IVaultEmbeddingProvider embeddingProvider,
    IVaultChunkStore chunkStore,
    IInvitationClock clock)
{
    public async Task<VaultPipelineIngestionOutcome> IngestAsync(
        ActorContext? actor,
        VaultIngestInput input,
        ReadOnlyMemory<byte> contentBytes,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(input);

        var invitationActor = actor is null
            ? new InvitationActor(null, null, false)
            : new InvitationActor(actor.UserId, actor.Role switch
            {
                ActorRole.Owner => AccountCategories.ProjectOwner,
                ActorRole.ContractorPm => AccountCategories.ContractorPm,
                ActorRole.SiteSupervisor => AccountCategories.SiteSupervisor,
                ActorRole.PlatformAdmin => AccountCategories.PlatformAdmin,
                _ => "Unknown"
            }, true);

        if (!string.IsNullOrWhiteSpace(input.ClientOrganisationId)
            || !invitationActor.IsAuthenticated
            || !string.Equals(invitationActor.AccountCategory, AccountCategories.ContractorPm, StringComparison.Ordinal))
        {
            CompanyVaultRules.TryResolveOrg(
                invitationActor,
                [],
                [],
                input.ClientOrganisationId,
                DateOnly.FromDateTime(clock.UtcNow.UtcDateTime),
                out _,
                out var deniedFailure,
                out var deniedMessage);
            return VaultPipelineIngestionOutcome.Fail(deniedFailure!, deniedMessage!);
        }

        var memberships = await store.ListMembershipsAsync(actor!.UserId, cancellationToken);
        var orgIds = PrivateInvitationRules.ActivePmOrgIds(actor.UserId, memberships);
        var org = orgIds.Count == 1 ? await store.FindOrganisationAsync(orgIds[0], cancellationToken) : null;
        IReadOnlyList<Organisation> orgs = org is null ? [] : [org];
        if (!CompanyVaultRules.TryResolveOrg(
                invitationActor,
                memberships,
                orgs,
                null,
                DateOnly.FromDateTime(clock.UtcNow.UtcDateTime),
                out var orgId,
                out var orgFailure,
                out var orgMessage))
        {
            return VaultPipelineIngestionOutcome.Fail(orgFailure!, orgMessage!);
        }

        var vault = await store.FindActiveVaultAsync(orgId!, cancellationToken);
        var existingDocs = vault is null ? [] : await store.ListDocumentsAsync(orgId!, vault.Id, cancellationToken);
        var asset = string.IsNullOrWhiteSpace(input.FileAssetId)
            ? null
            : await store.FindOwnFileAsync(orgId!, input.FileAssetId, cancellationToken);

        var planOutcome = CompanyVaultRules.PlanIngestion(orgId!, vault, existingDocs, asset, input);
        if (!planOutcome.Succeeded || planOutcome.Plan is null || vault is null || asset is null)
        {
            return VaultPipelineIngestionOutcome.Fail(
                planOutcome.Failure ?? VaultFailures.InvalidInput,
                planOutcome.Message);
        }

        VaultExtractionResult extracted;
        try
        {
            extracted = await extractor.ExtractTextAsync(contentBytes, input.MimeType!, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return VaultPipelineIngestionOutcome.Fail(VaultFailures.ProviderFailed, "Document text extraction failed.");
        }

        if (!extracted.Succeeded)
        {
            var code = extracted.Status == VaultExtractionStatus.UnsupportedMimeType
                ? VaultFailures.InvalidInput
                : VaultFailures.ProviderFailed;
            return VaultPipelineIngestionOutcome.Fail(code, extracted.FailureReason ?? "Text extraction could not complete.");
        }

        var drafts = chunker.Chunk(extracted.ExtractedText!);
        if (drafts.Count == 0)
        {
            return VaultPipelineIngestionOutcome.Fail(VaultFailures.InvalidInput, "Document produced zero usable text chunks.");
        }

        var docId = "cdoc_" + Guid.NewGuid().ToString("N");
        var version = CompanyVaultRules.VersionOf(new CompanyAiKnowledgeDoc
        {
            Id = docId,
            VaultId = vault.Id,
            OrgId = orgId!,
            DocumentTitle = planOutcome.Plan.DocumentTitle,
            MimeType = planOutcome.Plan.MimeType,
            DocType = planOutcome.Plan.DocType,
            Status = VaultDocumentStates.Indexed,
            UploadedByUserId = actor.UserId,
            CreatedAt = clock.UtcNow
        });

        var persisted = new List<VaultPersistedChunk>(drafts.Count);
        var allEmbedded = embeddingProvider.IsConfigured;
        var limitations = new List<string>();

        foreach (var draft in drafts)
        {
            var hasVector = false;
            float[]? vector = null;
            string? embeddingModel = null;
            if (embeddingProvider.IsConfigured)
            {
                VaultEmbeddingResult emb;
                try
                {
                    emb = await embeddingProvider.EmbedAsync(draft.ChunkText, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception)
                {
                    return VaultPipelineIngestionOutcome.Fail(VaultFailures.ProviderFailed, "Embedding provider failed.");
                }

                if (emb.Status == EmbeddingProviderStatus.TimedOut)
                {
                    return VaultPipelineIngestionOutcome.Fail(VaultFailures.ProviderTimeout, "Embedding provider timed out.");
                }

                if (!emb.Succeeded || emb.Vector!.Length != embeddingProvider.ExpectedDimension)
                {
                    return VaultPipelineIngestionOutcome.Fail(VaultFailures.ProviderFailed, emb.FailureReason ?? "Embedding validation failed.");
                }

                hasVector = true;
                vector = emb.Vector;
                embeddingModel = emb.ModelKey ?? embeddingProvider.ModelKey;
            }
            else
            {
                allEmbedded = false;
            }

            persisted.Add(new VaultPersistedChunk(
                ChunkId: $"chk_{docId}_{draft.ChunkIndex}",
                OrgId: orgId!,
                VaultId: vault.Id,
                DocumentId: docId,
                DocumentVersion: version,
                ChunkIndex: draft.ChunkIndex,
                Text: draft.ChunkText,
                TokenCount: draft.TokenCount,
                ContentHashSha256: draft.ContentHashSha256,
                HasEmbeddingVector: hasVector,
                EmbeddingVector: vector,
                EmbeddingModel: embeddingModel));
        }

        await chunkStore.SaveDocumentChunksAsync(orgId!, vault.Id, docId, version, persisted, cancellationToken);

        if (!allEmbedded)
        {
            limitations.Add("Embedding provider is unconfigured; lexical org-scoped chunks stored offline without pgvector similarity.");
        }

        return new VaultPipelineIngestionOutcome(
            Succeeded: true,
            Failure: null,
            Message: "Vault document extracted and chunked for org-scoped retrieval.",
            DocumentId: docId,
            DocumentStatus: VaultDocumentStates.Indexed,
            ChunkCount: persisted.Count,
            EmbeddingsGenerated: allEmbedded,
            Limitations: limitations);
    }
}
