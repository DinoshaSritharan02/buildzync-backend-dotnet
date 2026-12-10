namespace BuildZync.Domain.Modules.Advisory;

/// <summary>
/// Internal advisory shapes. These are not a frozen public API schema.
/// </summary>
public static class AdvisoryFeatures
{
    public const string MatchContractors = "ai-01-match-contractors";

    public const string ScopeDraft = "ai-02-scope-draft";

    public const string BudgetSanity = "ai-03-budget-sanity";
}

public static class AdvisoryFailures
{
    public const string Unauthenticated = "unauthenticated";

    public const string WrongRole = "wrong-role";

    public const string NotOwner = "not-owner";

    public const string ClientOwnerRejected = "client-owner-rejected";

    public const string ClientOrganisationRejected = "client-organisation-rejected";

    public const string InvalidInput = "invalid-input";

    public const string IncompleteInput = "incomplete-input";

    public const string InvalidMoney = "invalid-money";

    public const string QuotaExceeded = "quota-exceeded";

    public const string ProviderFailed = "provider-failed";

    public const string ProviderTimeout = "provider-timeout";

    public const string MalformedOutput = "malformed-output";
}

public static class AdvisoryLabels
{
    public const string Nature = "advisory";

    public const string QuotaUnset = "unset";

    public const string QuotaAllowed = "allowed";

    public const string QuotaExceeded = "exceeded";

    public const string PersistenceEphemeral = "ephemeral";

    public const string SuppliedFact = "supplied-fact";

    public const string Suggestion = "suggestion";

    public const string NeedsVerification = "needs-verification";
}

/// <summary>
/// PolicyApproved must be an explicit approval. The physical requests_per_hour default of 60 is not an approval.
/// </summary>
public sealed record AiQuotaSnapshot(bool PolicyApproved, int? RequestLimit, int UsedCount);

public sealed record AiQuotaDecision(string State, bool BlocksProvider, int? Remaining);

public sealed record SourceDisclosure(string Source, string Detail);

public sealed record AdvisoryDisposition(
    string SchemaVersion,
    string Nature,
    bool HumanReviewRequired,
    string QuotaState,
    bool UsageRecorded,
    string ProviderState,
    string Persistence,
    int InvitationsIssued,
    bool ProjectMutated,
    bool FinancialCommitment,
    string? ModelNarrative)
{
    public static AdvisoryDisposition Ephemeral(string schemaVersion, AiQuotaDecision quota) =>
        new(
            schemaVersion,
            AdvisoryLabels.Nature,
            true,
            quota.State,
            false,
            quota.BlocksProvider ? "not-called" : "pending",
            AdvisoryLabels.PersistenceEphemeral,
            0,
            false,
            false,
            null);

    public AdvisoryDisposition WithProvider(string providerState, string? narrative) =>
        this with { ProviderState = providerState, ModelNarrative = narrative };
}

public sealed record MatchInput(
    string? ProjectId,
    string? District,
    string? ProjectType,
    string? ScopeText,
    string? CidaGrade,
    string? ClientOwnerUserId,
    string? ClientOrganisationId);

public sealed record MatchFactor(string Code, string Evidence, string Result);

public sealed record MatchRecommendation(
    string OrganisationId,
    string TradingName,
    string CidaGrade,
    string LocationSummary,
    IReadOnlyList<string> ServiceCategories,
    IReadOnlyList<string> ServiceDistricts,
    int ExperienceYears,
    int CompletedBuildsCount,
    string? VerifiedScopeLabel,
    IReadOnlyList<MatchFactor> Factors,
    IReadOnlyList<string> MissingEvidence,
    IReadOnlyList<SourceDisclosure> Sources);

public sealed record MatchOutcome(
    bool Succeeded,
    string? Failure,
    string Message,
    AdvisoryDisposition? Disposition,
    IReadOnlyList<MatchRecommendation>? Recommendations,
    IReadOnlyList<string>? Limitations)
{
    public static MatchOutcome Ready(
        AdvisoryDisposition disposition,
        IReadOnlyList<MatchRecommendation> recommendations,
        IReadOnlyList<string> limitations) =>
        new(true, null, "Advisory contractor matches recorded.", disposition, recommendations, limitations);

    public static MatchOutcome Fail(string failure, string message) =>
        new(false, failure, message, null, null, null);

    public MatchOutcome WithDisposition(AdvisoryDisposition disposition) => this with { Disposition = disposition };
}

public sealed record ScopeDraftInput(
    string? ProjectId,
    string? ProjectType,
    string? District,
    string? Location,
    string? OwnerDescription,
    IReadOnlyList<string>? WorkAreas,
    IReadOnlyList<string>? Preferences,
    string? TimelineNote,
    string? Locale,
    string? ClientOwnerUserId);

public sealed record ScopeSection(string Code, string Origin, string Text);

public sealed record ScopeDraftOutcome(
    bool Succeeded,
    string? Failure,
    string Message,
    AdvisoryDisposition? Disposition,
    IReadOnlyList<ScopeSection>? Sections,
    IReadOnlyList<string>? Limitations)
{
    public static ScopeDraftOutcome Ready(
        AdvisoryDisposition disposition,
        IReadOnlyList<ScopeSection> sections,
        IReadOnlyList<string> limitations) =>
        new(true, null, "Advisory scope draft recorded.", disposition, sections, limitations);

    public static ScopeDraftOutcome Fail(string failure, string message) =>
        new(false, failure, message, null, null, null);

    public ScopeDraftOutcome WithDisposition(AdvisoryDisposition disposition) => this with { Disposition = disposition };
}

public sealed record ApprovedPriceReference(string SourceId, long LowMinorUnits, long HighMinorUnits, string Limitation);

public sealed record BudgetSanityInput(
    string? ProjectId,
    string? ProjectType,
    string? District,
    string? ScopeNote,
    string? TargetBudgetMinorUnitsWire,
    string? ClientOwnerUserId);

public sealed record BudgetSanityOutcome(
    bool Succeeded,
    string? Failure,
    string Message,
    AdvisoryDisposition? Disposition,
    bool SufficientEvidence,
    long? TargetMinorUnits,
    string? TargetSource,
    IReadOnlyList<string>? ReviewAreas,
    IReadOnlyList<SourceDisclosure>? Sources,
    IReadOnlyList<string>? Assumptions,
    IReadOnlyList<string>? Limitations)
{
    public static BudgetSanityOutcome Ready(
        AdvisoryDisposition disposition,
        bool sufficientEvidence,
        long? targetMinorUnits,
        string? targetSource,
        IReadOnlyList<string> reviewAreas,
        IReadOnlyList<SourceDisclosure> sources,
        IReadOnlyList<string> assumptions,
        IReadOnlyList<string> limitations) =>
        new(
            true,
            null,
            "Advisory budget review recorded.",
            disposition,
            sufficientEvidence,
            targetMinorUnits,
            targetSource,
            reviewAreas,
            sources,
            assumptions,
            limitations);

    public static BudgetSanityOutcome Fail(string failure, string message) =>
        new(false, failure, message, null, false, null, null, null, null, null, null);

    public BudgetSanityOutcome WithDisposition(AdvisoryDisposition disposition) => this with { Disposition = disposition };
}
