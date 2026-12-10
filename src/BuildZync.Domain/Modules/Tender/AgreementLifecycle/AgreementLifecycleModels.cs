namespace BuildZync.Domain.Modules.Tender.AgreementLifecycle;

/// <summary>
/// Ordinary review and confirmation. These labels are internal.
/// They are not a frozen wire enum and they are not a legal signature.
/// </summary>
public static class AgreementLifecyclePolicy
{
    public const bool LegalSignatureApproved = false;

    public const bool ActivationReleaseApproved = false;

    public const bool OutboxPersistenceApproved = false;

    public const string ConfirmationAction = "platform-confirmation";

    public const string ActiveStatusLabel = "Active";
}

public static class AgreementLifecycleFailures
{
    public const string Unauthenticated = "unauthenticated";

    public const string WrongRole = "wrong-role";

    public const string NotOwner = "not-owner";

    public const string NotFound = "not-found";

    public const string ClientOrganisationRejected = "client-organisation-rejected";

    public const string StaleVersion = "stale-version";

    public const string DuplicateSelection = "duplicate-selection";

    public const string NotSubmitted = "not-submitted";

    public const string OneSided = "one-sided-confirmation";

    public const string AlreadyActive = "already-active";

    public const string ActivationBlocked = "activation-policy-blocked";

    public const string OutboxBlocked = "outbox-not-approved";
}

public sealed record SelectedQuotation(
    string ProjectId,
    string RoundId,
    string InvitationId,
    string QuotationId,
    int VersionNo,
    string OrganisationId,
    string SelectedByUserId,
    DateTimeOffset SelectedAt);

public sealed record AgreementSnapshot(
    string AgreementId,
    string ProjectId,
    string QuotationId,
    int QuotationVersion,
    string OrganisationId,
    string OwnerUserId,
    int Version,
    string Fingerprint,
    bool OwnerConfirmed,
    string? OwnerConfirmedByUserId,
    DateTimeOffset? OwnerConfirmedAt,
    bool ContractorConfirmed,
    string? ContractorConfirmedByUserId,
    DateTimeOffset? ContractorConfirmedAt,
    long RowVersion)
{
    public bool BothConfirmedSameVersion =>
        OwnerConfirmed && ContractorConfirmed && OwnerConfirmedAt is not null && ContractorConfirmedAt is not null;
}

public sealed record ActivationEventDraft(
    string EventId,
    int SchemaVersion,
    string ProjectId,
    string AgreementId,
    int AgreementVersion,
    string QuotationId,
    int QuotationVersion,
    DateTimeOffset OccurredAt);

public sealed record LifecycleOutcome<T>(bool Succeeded, string? Failure, string Message, T? Value)
{
    public static LifecycleOutcome<T> Ready(T value, string message) => new(true, null, message, value);

    public static LifecycleOutcome<T> Fail(string failure, string message) => new(false, failure, message, default);
}
