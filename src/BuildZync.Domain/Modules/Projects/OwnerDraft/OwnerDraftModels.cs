namespace BuildZync.Domain.Modules.Projects.OwnerDraft;

/// <summary>
/// Server-resolved actor for internal draft rules.
/// Account category comes from the authenticated session, never from a client field.
/// </summary>
public sealed record DraftActor(string? UserId, string? AccountCategory, bool IsAuthenticated);

public static class DraftFailures
{
    public const string Unauthenticated = "unauthenticated";

    public const string WrongRole = "wrong-role";

    public const string NotOwner = "not-owner";

    public const string NotFound = "not-found";

    public const string ClientProjectIdRejected = "client-project-id-rejected";

    public const string ClientOwnerRejected = "client-owner-rejected";

    public const string InvalidMetadata = "invalid-metadata";

    public const string NotDraft = "not-draft";

    public const string TransitionRejected = "transition-rejected";

    public const string StaleVersion = "stale-version";

    public const string ForeignDocument = "foreign-document";

    public const string EmptyEdit = "empty-edit";

    public const string IdConflict = "id-conflict";
}

/// <summary>
/// Internal result. Failure codes are not HTTP statuses and are not a frozen error envelope.
/// </summary>
public sealed record DraftOutcome(
    bool Succeeded,
    string? Failure,
    string Message,
    Project? Project,
    OwnedScopeDocument? Document)
{
    public static DraftOutcome Ok(Project project) =>
        new(true, null, "Draft recorded.", project, null);

    public static DraftOutcome WithDocument(Project project, OwnedScopeDocument document) =>
        new(true, null, "Scope document stays on the owning draft.", project, document);

    public static DraftOutcome Fail(string failure, string message) =>
        new(false, failure, message, null, null);
}

/// <summary>
/// Owner-visible association. File URL, file name and storage key are omitted.
/// </summary>
public sealed record OwnedScopeDocument(string AttachmentId, string ProjectId);

public sealed record DraftCreateInput(
    string? Title,
    string? District,
    string? Location,
    string? ProjectType,
    string? ClientSuppliedProjectId,
    string? ClientSuppliedOwnerUserId,
    long? BaselineBudgetMinorUnits = null,
    int? RequestedHandoverMonths = null,
    DateOnly? OwnerRequiredStartDate = null);

public sealed record DraftEditInput(
    string? Title,
    string? District,
    string? Location,
    string? ProjectType,
    string? ClientSuppliedProjectId,
    string? ClientSuppliedOwnerUserId,
    long? BaselineBudgetMinorUnits = null,
    int? RequestedHandoverMonths = null,
    DateOnly? OwnerRequiredStartDate = null)
{
    public bool HasMetadata =>
        Title is not null
        || District is not null
        || Location is not null
        || ProjectType is not null
        || BaselineBudgetMinorUnits is not null
        || RequestedHandoverMonths is not null
        || OwnerRequiredStartDate is not null;
}

public interface IDraftIdGenerator
{
    string NewProjectId();

    string NewProjectCode();
}

/// <summary>
/// Matches existing identity ids: a short prefix plus a 32-character hex GUID.
/// Project codes are opaque 32-character storage tokens. A display format is not approved.
/// </summary>
public sealed class GuidDraftIdGenerator : IDraftIdGenerator
{
    public string NewProjectId() => "prj_" + Guid.NewGuid().ToString("N");

    public string NewProjectCode() => Guid.NewGuid().ToString("N");
}
