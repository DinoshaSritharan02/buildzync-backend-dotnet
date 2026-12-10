using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;

namespace BuildZync.Domain.Modules.Advisory;

public static class CompanyVaultRules
{
    public const string QuerySchemaVersion = "buildzync.internal.ai-07.v1";

    public const string IngestSchemaVersion = "buildzync.internal.ai-07-ingest.v1";

    private static readonly string[] DocTypes =
    [
        "PastBOQ",
        "SafetyManual",
        "TechnicalSpec",
        "SupplierDirectory",
        "ContractTemplate"
    ];

    private static readonly string[] MimeTypes =
    [
        "application/pdf",
        "text/plain",
        "application/vnd.ms-excel"
    ];

    public static bool TryResolveOrg(
        InvitationActor actor,
        IReadOnlyList<OrganisationMembership> memberships,
        IReadOnlyList<Organisation> organisations,
        string? clientOrganisationId,
        DateOnly asOf,
        out string? orgId,
        out string? failure,
        out string? message)
    {
        orgId = null;
        if (!string.IsNullOrWhiteSpace(clientOrganisationId))
        {
            failure = VaultFailures.ClientOrganisationRejected;
            message = "The organisation is taken from the active membership.";
            return false;
        }

        if (!actor.IsAuthenticated || string.IsNullOrWhiteSpace(actor.UserId))
        {
            failure = VaultFailures.Unauthenticated;
            message = "Authentication is required.";
            return false;
        }

        if (!string.Equals(actor.AccountCategory, AccountCategories.ContractorPm, StringComparison.Ordinal))
        {
            failure = VaultFailures.WrongRole;
            message = "This action is limited to the contractor PM.";
            return false;
        }

        var orgIds = PrivateInvitationRules.ActivePmOrgIds(actor.UserId, memberships);
        if (orgIds.Count == 0)
        {
            failure = VaultFailures.NotAvailable;
            message = "The vault is not available.";
            return false;
        }

        if (orgIds.Count != 1)
        {
            failure = VaultFailures.OrganisationAmbiguous;
            message = "One active contractor organisation must be selected by the server.";
            return false;
        }

        var organisation = organisations.FirstOrDefault(candidate => string.Equals(candidate.Id, orgIds[0], StringComparison.Ordinal));
        if (organisation is null || !PrivateInvitationRules.IsEligible(organisation, asOf))
        {
            failure = VaultFailures.NotAvailable;
            message = "The vault is not available.";
            return false;
        }

        orgId = organisation.Id;
        failure = null;
        message = null;
        return true;
    }

    public static VaultQueryOutcome Query(
        string orgId,
        CompanyAiVault? vault,
        IReadOnlyList<CompanyAiKnowledgeDoc> documents,
        VaultRetrievalBatch batch,
        VaultQueryInput input,
        AiQuotaDecision quota)
    {
        if (vault is null
            || !string.Equals(vault.OrgId, orgId, StringComparison.Ordinal)
            || !string.Equals(vault.Status, "Active", StringComparison.Ordinal))
        {
            return VaultQueryOutcome.Fail(VaultFailures.NotAvailable, "The vault is not available.");
        }

        if (!string.Equals(batch.OrgId, orgId, StringComparison.Ordinal))
        {
            return VaultQueryOutcome.Fail(VaultFailures.NotAvailable, "The vault is not available.");
        }

        if (input.MaxCitations is < 1 or > 20)
        {
            return VaultQueryOutcome.Fail(VaultFailures.InvalidInput, "The citation limit is not valid.");
        }

        if (!AdvisorySafety.TryOwnerText(input.Question, out var question, out _))
        {
            return VaultQueryOutcome.Fail(VaultFailures.InvalidInput, "The question is not valid.");
        }

        if (string.IsNullOrWhiteSpace(question))
        {
            return VaultQueryOutcome.Fail(VaultFailures.InvalidInput, "The question is not valid.");
        }

        var limit = input.MaxCitations ?? 20;
        var permitted = input.PermittedSourceIds?.Where(id => !string.IsNullOrWhiteSpace(id)).ToHashSet(StringComparer.Ordinal);
        var indexed = documents
            .Where(document =>
                string.Equals(document.OrgId, orgId, StringComparison.Ordinal)
                && string.Equals(document.VaultId, vault.Id, StringComparison.Ordinal)
                && string.Equals(document.Status, VaultDocumentStates.Indexed, StringComparison.Ordinal))
            .ToDictionary(document => document.Id, StringComparer.Ordinal);
        var tokens = Tokens(question);
        var citations = batch.Chunks
            .Where(chunk =>
                string.Equals(chunk.OrgId, orgId, StringComparison.Ordinal)
                && string.Equals(chunk.VaultId, vault.Id, StringComparison.Ordinal)
                && indexed.TryGetValue(chunk.DocumentId, out var document)
                && string.Equals(chunk.DocumentVersion, VersionOf(document), StringComparison.Ordinal)
                && (permitted is null || permitted.Contains(chunk.DocumentId))
                && tokens.Any(token => chunk.Text.Contains(token, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(chunk => chunk.ChunkIndex)
            .ThenBy(chunk => chunk.ChunkId, StringComparer.Ordinal)
            .Select(chunk => ToCitation(chunk))
            .Where(citation => citation is not null)
            .Cast<VaultCitation>()
            .Take(limit)
            .ToArray();
        var limitations = BaseLimitations(quota);
        limitations.Add("Retrieval mode is " + batch.Mode + ". This is not a production semantic search.");
        if (citations.Length == 0)
        {
            limitations.Add("Authorized vault evidence is insufficient. No rate or conclusion was generated.");
            return VaultQueryOutcome.Ready(
                AdvisoryDisposition.Ephemeral(QuerySchemaVersion, quota),
                "The vault does not contain authorized evidence for this question.",
                [],
                batch.Mode,
                limitations);
        }

        return VaultQueryOutcome.Ready(
            AdvisoryDisposition.Ephemeral(QuerySchemaVersion, quota),
            "Company vault text for PM review. " + string.Join(" ", citations.Select(citation => citation.Excerpt)),
            citations,
            batch.Mode,
            limitations);
    }

    public static VaultIngestOutcome PlanIngestion(
        string orgId,
        CompanyAiVault? vault,
        IReadOnlyList<CompanyAiKnowledgeDoc> existing,
        FileAsset? asset,
        VaultIngestInput input)
    {
        if (vault is null
            || !string.Equals(vault.OrgId, orgId, StringComparison.Ordinal)
            || !string.Equals(vault.Status, "Active", StringComparison.Ordinal))
        {
            return VaultIngestOutcome.Fail(VaultFailures.NotAvailable, "The vault is not available.");
        }

        if (!AdvisorySafety.TryOwnerText(input.DocumentTitle, out var title, out _)
            || string.IsNullOrWhiteSpace(title)
            || title.Length > 200
            || title.Contains('\n', StringComparison.Ordinal)
            || !DocTypes.Contains(input.DocType, StringComparer.Ordinal)
            || !MimeTypes.Contains(input.MimeType, StringComparer.Ordinal))
        {
            return VaultIngestOutcome.Fail(VaultFailures.InvalidInput, "The document request is not valid.");
        }

        if (asset is null
            || !string.Equals(asset.Id, input.FileAssetId, StringComparison.Ordinal)
            || !string.Equals(asset.OrgId, orgId, StringComparison.Ordinal)
            || !string.Equals(asset.StorageState, "Active", StringComparison.Ordinal)
            || !string.Equals(asset.AccessClass, "ContractorPrivate", StringComparison.Ordinal))
        {
            return VaultIngestOutcome.Fail(VaultFailures.NotAvailable, "The document is not available.");
        }

        if (existing.Any(document =>
                string.Equals(document.OrgId, orgId, StringComparison.Ordinal)
                && string.Equals(document.VaultId, vault.Id, StringComparison.Ordinal)
                && string.Equals(document.FileAssetId, asset.Id, StringComparison.Ordinal)
                && !string.Equals(document.Status, VaultDocumentStates.Failed, StringComparison.Ordinal)))
        {
            return VaultIngestOutcome.Fail(VaultFailures.DuplicateDocument, "An active document for this file already exists.");
        }

        return VaultIngestOutcome.Ready(
            new VaultIngestPlan(orgId, vault.Id, asset.Id, title, input.DocType!, input.MimeType!, VaultDocumentStates.Uploaded, 0, false),
            [
                "No text extraction, OCR, malware scanner, or embedding provider is configured.",
                "The plan is not persisted and no chunk was created.",
                "Malware scanning has no column on file_assets. Only an Active ContractorPrivate asset can be planned."
            ]);
    }

    public static bool CitationIsAuthorized(
        VaultCitation citation,
        string orgId,
        CompanyAiVault vault,
        IReadOnlyList<CompanyAiKnowledgeDoc> documents,
        IReadOnlyList<VaultChunkEvidence> evidence)
    {
        var document = documents.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, citation.SourceDocumentId, StringComparison.Ordinal)
            && string.Equals(candidate.OrgId, orgId, StringComparison.Ordinal)
            && string.Equals(candidate.VaultId, vault.Id, StringComparison.Ordinal)
            && string.Equals(candidate.Status, VaultDocumentStates.Indexed, StringComparison.Ordinal));
        var chunk = evidence.FirstOrDefault(candidate =>
            string.Equals(candidate.ChunkId, citation.ChunkId, StringComparison.Ordinal)
            && string.Equals(candidate.OrgId, orgId, StringComparison.Ordinal)
            && string.Equals(candidate.DocumentId, citation.SourceDocumentId, StringComparison.Ordinal));
        return document is not null
            && chunk is not null
            && string.Equals(chunk.DocumentVersion, VersionOf(document), StringComparison.Ordinal)
            && string.Equals(citation.DocumentVersion, chunk.DocumentVersion, StringComparison.Ordinal);
    }

    public static string VersionOf(CompanyAiKnowledgeDoc document) =>
        document.CreatedAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'");

    private static VaultCitation? ToCitation(VaultChunkEvidence chunk)
    {
        if (!AdvisorySafety.TryOwnerText(chunk.Text, out var text, out _) || string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return new VaultCitation(chunk.DocumentId, chunk.ChunkId, text, chunk.DocumentVersion);
    }

    private static List<string> BaseLimitations(AiQuotaDecision quota)
    {
        var limitations = new List<string>
        {
            "This answer is advisory and requires contractor PM review.",
            "Citations are limited to chunks retrieved for the caller's organisation."
        };
        if (quota.State == AdvisoryLabels.QuotaUnset)
        {
            limitations.Add("Usage quota policy is unset. Vault token and request defaults were not applied.");
        }

        return limitations;
    }

    private static IReadOnlyList<string> Tokens(string question) =>
        question.Split([' ', '\n', '\t', ',', '.', ';', ':', '?', '!'], StringSplitOptions.RemoveEmptyEntries)
            .Where(token => token.Length >= 4)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
}
