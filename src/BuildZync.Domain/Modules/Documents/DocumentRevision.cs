namespace BuildZync.Domain.Modules.Documents;

/// <summary>
/// Immutable document revision (DB v3.2 T71).
/// Upload creates Internal/Draft — never Owner-published until PM Publish.
/// </summary>
public sealed record DocumentRevision(
    Guid Id,
    Guid DocumentId,
    Guid ProjectId,
    string RevisionCode,
    Guid FileAssetId,
    string ObjectKey,
    string MimeType,
    long SizeBytes,
    Guid UploadedByUserId,
    DocumentReviewState ReviewState,
    DocumentPublicationState PublicationState,
    Guid? PublishedByPmUserId,
    DateTimeOffset? PublishedAt,
    DateTimeOffset? AcknowledgedByOwnerAt,
    DateTimeOffset CreatedAt);
