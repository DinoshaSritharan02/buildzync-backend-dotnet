namespace BuildZync.Domain.Modules.Advisory;

/// <summary>
/// Internal vault and BOQ-draft shapes. These are not a frozen public API schema.
/// </summary>
public static class VaultFailures
{
    public const string Unauthenticated = "unauthenticated";

    public const string WrongRole = "wrong-role";

    public const string ClientOrganisationRejected = "client-organisation-rejected";

    public const string ClientInvitationRejected = "client-invitation-rejected";

    public const string OrganisationAmbiguous = "organisation-ambiguous";

    public const string NotAvailable = "not-available";

    public const string InvalidInput = "invalid-input";

    public const string InvalidMoney = "invalid-money";

    public const string InvalidQuantity = "invalid-quantity";

    public const string DuplicateDocument = "duplicate-document";

    public const string QuotaExceeded = "quota-exceeded";

    public const string ProviderFailed = "provider-failed";

    public const string ProviderTimeout = "provider-timeout";

    public const string MalformedOutput = "malformed-output";
}

public static class VaultDocumentStates
{
    public const string Uploaded = "Uploaded";

    public const string Processing = "Processing";

    public const string Indexed = "Indexed";

    public const string Failed = "Failed";
}

public sealed record VaultChunkEvidence(
    string ChunkId,
    string DocumentId,
    string VaultId,
    string OrgId,
    int ChunkIndex,
    string Text,
    string DocumentVersion);

public sealed record VaultRetrievalScope(string OrgId, string VaultId, IReadOnlySet<string>? DocumentIds, string? QueryText = null);

public sealed record VaultRetrievalBatch(string OrgId, IReadOnlyList<VaultChunkEvidence> Chunks, string Mode);

public sealed record VaultCitation(string SourceDocumentId, string ChunkId, string Excerpt, string DocumentVersion);

public sealed record VaultQueryInput(
    string? Question,
    IReadOnlyList<string>? PermittedSourceIds,
    int? MaxCitations,
    string? ClientOrganisationId);

public sealed record VaultQueryOutcome(
    bool Succeeded,
    string? Failure,
    string Message,
    AdvisoryDisposition? Disposition,
    string? Answer,
    IReadOnlyList<VaultCitation>? Citations,
    int? TokensUsed,
    string? RetrievalMode,
    IReadOnlyList<string>? Limitations)
{
    public static VaultQueryOutcome Ready(
        AdvisoryDisposition disposition,
        string answer,
        IReadOnlyList<VaultCitation> citations,
        string retrievalMode,
        IReadOnlyList<string> limitations) =>
        new(true, null, "Advisory vault answer recorded.", disposition, answer, citations, 0, retrievalMode, limitations);

    public static VaultQueryOutcome Fail(string failure, string message) =>
        new(false, failure, message, null, null, null, null, null, null);

    public VaultQueryOutcome WithDisposition(AdvisoryDisposition disposition) => this with { Disposition = disposition };
}

public sealed record VaultIngestInput(
    string? FileAssetId,
    string? DocumentTitle,
    string? DocType,
    string? MimeType,
    string? ClientOrganisationId);

public sealed record VaultIngestPlan(
    string OrgId,
    string VaultId,
    string FileAssetId,
    string DocumentTitle,
    string DocType,
    string MimeType,
    string Status,
    int ChunkCount,
    bool Persisted);

public sealed record VaultIngestOutcome(
    bool Succeeded,
    string? Failure,
    string Message,
    VaultIngestPlan? Plan,
    IReadOnlyList<string>? Limitations)
{
    public static VaultIngestOutcome Ready(VaultIngestPlan plan, IReadOnlyList<string> limitations) =>
        new(true, null, "Vault ingestion plan recorded.", plan, limitations);

    public static VaultIngestOutcome Fail(string failure, string message) =>
        new(false, failure, message, null, null);
}

public sealed record BoqDraftInput(
    string? ProjectId,
    string? Assumptions,
    string? QuantityWire,
    string? RateWire,
    string? ClientOrganisationId,
    string? ClientInvitationId,
    string? ClientDrawingUrl);

public sealed record BoqSuggestionLine(
    string Origin,
    string? Stage,
    string Description,
    string? Unit,
    decimal? Quantity,
    long? RateMinorUnits,
    long? AmountMinorUnits,
    string? Assumption,
    string MissingInformation,
    IReadOnlyList<VaultCitation> Citations);

public sealed record BoqDraftHeader(
    string ProjectId,
    string InvitationId,
    string OrganisationId,
    string ProjectType,
    string District,
    string TenderTitle);

public sealed record BoqDraftOutcome(
    bool Succeeded,
    string? Failure,
    string Message,
    AdvisoryDisposition? Disposition,
    BoqDraftHeader? Header,
    IReadOnlyList<BoqSuggestionLine>? Lines,
    bool RequiresPmReview,
    bool QuotationSubmitted,
    IReadOnlyList<string>? Limitations)
{
    public static BoqDraftOutcome Ready(
        AdvisoryDisposition disposition,
        BoqDraftHeader header,
        IReadOnlyList<BoqSuggestionLine> lines,
        IReadOnlyList<string> limitations) =>
        new(true, null, "Advisory BOQ draft recorded.", disposition, header, lines, true, false, limitations);

    public static BoqDraftOutcome Fail(string failure, string message) =>
        new(false, failure, message, null, null, null, false, false, null);

    public BoqDraftOutcome WithDisposition(AdvisoryDisposition disposition) => this with { Disposition = disposition };
}
