using BuildZync.Domain.Modules.Organisations;

namespace BuildZync.Domain.Modules.Tender.PrivateInvitation;

/// <summary>
/// Server-resolved actor. Account category comes from the authenticated session.
/// </summary>
public sealed record InvitationActor(string? UserId, string? AccountCategory, bool IsAuthenticated);

public static class InvitationKinds
{
    public const string DirectQuotation = "DirectQuotation";

    public const string Competitive = "Competitive";
}

public static class InvitationStatuses
{
    public const string Invited = "Invited";

    public const string Awarded = "Awarded";

    public const string NotSelected = "NotSelected";
}

public static class RoundStatuses
{
    public const string Open = "Open";
}

public static class ContractorVerificationStates
{
    public const string Verified = "Verified";
}

public static class InvitationFailures
{
    public const string Unauthenticated = "unauthenticated";

    public const string WrongRole = "wrong-role";

    public const string NotOwner = "not-owner";

    public const string NotFound = "not-found";

    public const string ClientProjectIdRejected = "client-project-id-rejected";

    public const string ClientOwnerRejected = "client-owner-rejected";

    public const string InvalidMetadata = "invalid-metadata";

    public const string NotDraft = "not-draft";

    public const string FirmCountRejected = "firm-count-rejected";

    public const string DuplicateFirm = "duplicate-firm";

    public const string FirmNotFound = "firm-not-found";

    public const string FirmIneligible = "firm-ineligible";

    public const string IdConflict = "id-conflict";

    public const string ClientOrganisationRejected = "client-organisation-rejected";

    public const string InvalidTransition = "invalid-transition";

    public const string StaleResponse = "stale-response";
}

public static class InvitationDecisions
{
    public const string Accept = "Accept";

    public const string Decline = "Decline";
}

/// <summary>
/// Internal result. Failure codes are not HTTP statuses.
/// A failed result carries no round, invitation, or directory body.
/// </summary>
public sealed record PrivateInvitationOutcome(
    bool Succeeded,
    string? Failure,
    string Message,
    TenderRound? Round,
    IReadOnlyList<TenderInvitation>? Invitations,
    IReadOnlyList<ContractorPublicCard>? Directory,
    InvitationDocumentView? Document = null)
{
    public static PrivateInvitationOutcome Issued(TenderRound round, IReadOnlyList<TenderInvitation> invitations) =>
        new(true, null, "Private invitations recorded.", round, invitations, null);

    public static PrivateInvitationOutcome Visible(IReadOnlyList<TenderInvitation> invitations) =>
        new(true, null, "Visible invitations recorded.", null, invitations, null);

    public static PrivateInvitationOutcome Found(IReadOnlyList<ContractorPublicCard> directory) =>
        new(true, null, "Verified contractor directory recorded.", null, null, directory);

    public static PrivateInvitationOutcome Shared(InvitationDocumentView document) =>
        new(true, null, "Tender file reference recorded.", null, null, null, document);

    public static PrivateInvitationOutcome Fail(string failure, string message) =>
        new(false, failure, message, null, null, null);
}

/// <summary>
/// File reference visible to the invited firm. Storage URLs are not part of this view.
/// </summary>
public sealed record InvitationDocumentView(string DocumentId, string InvitationId, string ProjectAttachmentId);

public sealed record InvitationResponseInput(
    string? InvitationId,
    string? Decision,
    string? Explanation,
    string? ClientSuppliedOrganisationId,
    string? ReasonCode = null);

/// <summary>
/// Directory fields the organisation table describes as public profile data.
/// Registration number, head office, legal name and the PM user id are omitted.
/// </summary>
public sealed record ContractorPublicCard(
    string OrganisationId,
    string TradingName,
    string CidaGrade,
    string LocationSummary,
    IReadOnlyList<string> ServiceCategories,
    IReadOnlyList<string> ServiceDistricts,
    int ExperienceYears,
    int? OnTimeRatePct,
    decimal? RatingAvg,
    int ReviewCount,
    int CompletedBuildsCount,
    string? Bio,
    string? ThumbnailUrl,
    string? CoverImageUrl,
    string? VerifiedScopeLabel,
    string VerificationState = ContractorVerificationStates.Verified,
    bool IsFeaturedOnLanding = false,
    string VerificationTier = "None",
    string? CidaRegNo = null,
    string? CidaSpecialty = null,
    string? CidaExpiresAt = null,
    bool IsCidaActive = false);

public sealed record ContractorDirectoryFilter(string? District, string? CidaGrade, string? Category, bool FeaturedOnly = false);

public sealed record InvitationIssueInput(
    string? ProjectId,
    string? Kind,
    IReadOnlyList<string?>? ContractorOrgIds,
    DateOnly? SubmissionDeadline,
    string? ClientSuppliedProjectId,
    string? ClientSuppliedOwnerUserId,
    bool DiscloseBudget = false,
    int? SubmissionWindowDays = null,
    int? AwardWindowDays = null);

public interface IPrivateInvitationIdGenerator
{
    string NewRoundId();

    string NewInvitationId();

    string NewTenderRef();
}

/// <summary>
/// Opaque ids. A display reference such as TND-2026-004 is not an approved format.
/// </summary>
public sealed class GuidPrivateInvitationIdGenerator : IPrivateInvitationIdGenerator
{
    public string NewRoundId() => "rnd_" + Guid.NewGuid().ToString("N");

    public string NewInvitationId() => "tin_" + Guid.NewGuid().ToString("N");

    public string NewTenderRef() => "tnd_" + Guid.NewGuid().ToString("N");
}
