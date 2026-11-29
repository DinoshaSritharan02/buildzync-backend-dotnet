using System.Security.Cryptography;
using System.Text;
using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.CompanyVault;
using BuildZync.Application.Features.OwnerAdvisory;
using BuildZync.Application.Features.PrivateInvitations;
using BuildZync.Application.Identity;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Advisory;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;

namespace BuildZync.Application.Tests;

/// <summary>
/// Application-layer unit tests for M2-12 CompanyVaultIngestionOrchestrator boundaries
/// and M3-08 ProjectActivationEventContractV1 schema/GUID mapping invariants.
/// </summary>
public class SprintRemainingApplicationTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CompanyVaultIngestionOrchestrator_enforces_pm_ownership_extraction_and_cancellation()
    {
        var store = new TestVaultStore();
        var chunkStore = new StubChunkStore();
        var orchestrator = new CompanyVaultIngestionOrchestrator(
            store,
            new StubExtractor(),
            new StubChunker(),
            new StubEmbeddingProvider(false, 1536, VaultEmbeddingResult.Unavailable("unconfigured")),
            chunkStore,
            new FixedClock(Now));

        var owner = new ActorContext { UserId = "usr_owner", Role = ActorRole.Owner };
        var deniedOwner = await orchestrator.IngestAsync(
            owner,
            new VaultIngestInput("fil_a", "Manual", "TechnicalSpec", "text/plain", null),
            Encoding.UTF8.GetBytes("Valid content"),
            CancellationToken.None);
        Assert.False(deniedOwner.Succeeded);
        Assert.Equal(VaultFailures.WrongRole, deniedOwner.Failure);

        var pm = new ActorContext { UserId = "usr_pm_a", Role = ActorRole.ContractorPm };
        var clientOverride = await orchestrator.IngestAsync(
            pm,
            new VaultIngestInput("fil_a", "Manual", "TechnicalSpec", "text/plain", "org_other"),
            Encoding.UTF8.GetBytes("Valid content"),
            CancellationToken.None);
        Assert.False(clientOverride.Succeeded);
        Assert.Equal(VaultFailures.ClientOrganisationRejected, clientOverride.Failure);

        var ingested = await orchestrator.IngestAsync(
            pm,
            new VaultIngestInput("fil_a", "Roofing Manual", "TechnicalSpec", "text/plain", null),
            Encoding.UTF8.GetBytes("Clay tiles waterproofing spec"),
            CancellationToken.None);
        Assert.True(ingested.Succeeded);
        Assert.Equal(VaultDocumentStates.Indexed, ingested.DocumentStatus);
        Assert.Equal(1, ingested.ChunkCount);
        Assert.False(ingested.EmbeddingsGenerated);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            orchestrator.IngestAsync(
                pm,
                new VaultIngestInput("fil_a", "Manual", "TechnicalSpec", "text/plain", null),
                Encoding.UTF8.GetBytes("Valid content"),
                cts.Token));
    }

    [Fact]
    public async Task CompanyVaultIngestionOrchestrator_rejects_binary_pdf_and_bad_embedding_dimensions()
    {
        var store = new TestVaultStore();
        var chunkStore = new StubChunkStore();
        var pm = new ActorContext { UserId = "usr_pm_a", Role = ActorRole.ContractorPm };

        var binaryFail = new CompanyVaultIngestionOrchestrator(
            store,
            new StubExtractor(),
            new StubChunker(),
            new StubEmbeddingProvider(false, 1536, VaultEmbeddingResult.Unavailable("unconfigured")),
            chunkStore,
            new FixedClock(Now));

        var pdfOutcome = await binaryFail.IngestAsync(
            pm,
            new VaultIngestInput("fil_a", "Scanned PDF", "PastBOQ", "application/pdf", null),
            Encoding.UTF8.GetBytes("%PDF-1.7 binary"),
            CancellationToken.None);
        Assert.False(pdfOutcome.Succeeded);
        Assert.Equal(VaultFailures.InvalidInput, pdfOutcome.Failure);

        var dimFail = new CompanyVaultIngestionOrchestrator(
            store,
            new StubExtractor(),
            new StubChunker(),
            new StubEmbeddingProvider(true, 1536, new VaultEmbeddingResult(EmbeddingProviderStatus.Succeeded, new float[64], "stub", null)),
            chunkStore,
            new FixedClock(Now));
        var dimOutcome = await dimFail.IngestAsync(
            pm,
            new VaultIngestInput("fil_a", "Spec", "TechnicalSpec", "text/plain", null),
            Encoding.UTF8.GetBytes("Valid plain text"),
            CancellationToken.None);
        Assert.False(dimOutcome.Succeeded);
        Assert.Equal(VaultFailures.ProviderFailed, dimOutcome.Failure);
    }

    [Fact]
    public void ProjectActivationEventContractV1_validates_schema_and_maps_canonical_project_ids()
    {
        var projectGuid = Guid.Parse("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee");
        var canonical = $"prj_{projectGuid:N}";
        Assert.True(ProjectActivationEventContractV1.TryMapProjectGuid(canonical, out var mapped));
        Assert.Equal(projectGuid, mapped);
        Assert.False(ProjectActivationEventContractV1.TryMapProjectGuid("invalid-project-id", out _));

        var validJson = $$"""
            {
              "eventId": "evt_1",
              "schemaVersion": 1,
              "projectId": "{{canonical}}",
              "agreementId": "agr_1",
              "agreementVersion": 2,
              "quotationId": "qte_1",
              "quotationVersion": 1,
              "occurredAt": "2026-11-29T09:00:00Z"
            }
            """;
        Assert.True(ProjectActivationEventContractV1.TryDeserialize(validJson, out var parsed, out var err));
        Assert.Null(err);
        Assert.Equal("evt_1", parsed!.EventId);

        var wrongSchema = validJson.Replace("\"schemaVersion\": 1", "\"schemaVersion\": 99", StringComparison.Ordinal);
        Assert.False(ProjectActivationEventContractV1.TryDeserialize(wrongSchema, out _, out var schemaErr));
        Assert.Contains("invariants", schemaErr, StringComparison.Ordinal);
    }

    private sealed class FixedClock(DateTimeOffset now) : IInvitationClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class StubExtractor : IVaultTextExtractor
    {
        public Task<VaultExtractionResult> ExtractTextAsync(ReadOnlyMemory<byte> rawBytes, string mimeType, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!string.Equals(mimeType, "text/plain", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new VaultExtractionResult(VaultExtractionStatus.UnsupportedMimeType, null, "Unsupported MIME type."));
            }

            return Task.FromResult(new VaultExtractionResult(VaultExtractionStatus.Succeeded, Encoding.UTF8.GetString(rawBytes.Span), null));
        }
    }

    private sealed class StubChunker : IVaultDocumentChunker
    {
        public IReadOnlyList<VaultDocumentChunkDraft> Chunk(string text, int maxChunkChars = 800, int overlapChars = 100)
        {
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
            return [new VaultDocumentChunkDraft(0, text, text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length, hash)];
        }
    }

    private sealed class StubEmbeddingProvider(bool configured, int dim, VaultEmbeddingResult result) : IVaultEmbeddingProvider
    {
        public bool IsConfigured => configured;
        public int ExpectedDimension => dim;
        public string ModelKey => "stub-emb";
        public Task<VaultEmbeddingResult> EmbedAsync(string text, CancellationToken cancellationToken = default) =>
            Task.FromResult(result);
    }

    private sealed class StubChunkStore : IVaultChunkStore
    {
        private readonly List<VaultPersistedChunk> _chunks = [];

        public Task SaveDocumentChunksAsync(string orgId, string vaultId, string documentId, string documentVersion, IReadOnlyList<VaultPersistedChunk> chunks, CancellationToken ct = default)
        {
            _chunks.AddRange(chunks);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<VaultPersistedChunk>> ListChunksAsync(string orgId, string vaultId, IReadOnlySet<string>? documentIds, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<VaultPersistedChunk>>(_chunks.Where(c => c.OrgId == orgId && c.VaultId == vaultId).ToList());
    }

    private sealed class TestVaultStore : ICompanyVaultStore
    {
        public Task<IReadOnlyList<OrganisationMembership>> ListMembershipsAsync(string userId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<OrganisationMembership>>(
            [
                new OrganisationMembership
                {
                    Id = "mem_a",
                    OrgId = "org_a",
                    UserId = userId,
                    MembershipRole = AccountCategories.ContractorPm,
                    Status = "Active",
                    CreatedAt = Now
                }
            ]);

        public Task<Organisation?> FindOrganisationAsync(string orgId, CancellationToken ct) =>
            Task.FromResult<Organisation?>(new Organisation
            {
                Id = orgId,
                OwnerPmUserId = "usr_pm_a",
                LegalName = "Apex Builders Pvt Ltd",
                TradingName = "Apex",
                BusinessRegNo = "BRN-1",
                CidaGrade = "C2",
                LocationSummary = "Colombo",
                HeadOfficeAddress = "Colombo",
                ServiceCategories = ["Residential"],
                ServiceDistricts = ["Colombo"],
                VerificationState = "Verified",
                CreatedAt = Now
            });

        public Task<CompanyAiVault?> FindActiveVaultAsync(string orgId, CancellationToken ct) =>
            Task.FromResult<CompanyAiVault?>(new CompanyAiVault
            {
                Id = "vlt_a",
                OrgId = orgId,
                VaultName = "Vault",
                Status = "Active",
                CreatedAt = Now,
                UpdatedAt = Now
            });

        public Task<IReadOnlyList<CompanyAiKnowledgeDoc>> ListDocumentsAsync(string orgId, string vaultId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<CompanyAiKnowledgeDoc>>([]);

        public Task<BuildZync.Domain.Modules.Administration.FileAsset?> FindOwnFileAsync(string orgId, string fileAssetId, CancellationToken ct) =>
            Task.FromResult<BuildZync.Domain.Modules.Administration.FileAsset?>(new BuildZync.Domain.Modules.Administration.FileAsset
            {
                Id = fileAssetId,
                OrgId = orgId,
                UploadedByUserId = "usr_pm_a",
                ObjectKey = $"orgs/{orgId}/vault/{fileAssetId}.txt",
                MimeType = "text/plain",
                SizeBytes = 128,
                Sha256 = new string('a', 64),
                AccessClass = "ContractorPrivate",
                StorageState = "Active",
                CreatedAt = Now
            });

        public Task<IReadOnlyList<TenderInvitation>> ListInvitationsAsync(string projectId, string orgId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<TenderInvitation>>([]);

        public Task<Project?> FindProjectAsync(string projectId, CancellationToken ct) =>
            Task.FromResult<Project?>(null);

        public Task<AiQuotaSnapshot?> ReadServerQuotaAsync(CancellationToken ct) =>
            Task.FromResult<AiQuotaSnapshot?>(null);
    }
}
