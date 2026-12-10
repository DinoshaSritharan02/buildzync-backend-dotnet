namespace BuildZync.Contracts.Modules.Documents;

/// <summary>
/// Owner published-only document projection (M6-05).
/// Unpublished revisions never appear; ObjectKey / internal review state omitted.
/// </summary>
public sealed record OwnerPublishedDocumentDto(
    Guid DocumentId,
    Guid ProjectId,
    Guid RevisionId,
    string Title,
    string DocCode,
    string Category,
    string RevisionLabel,
    DateTimeOffset PublishedAt,
    bool RequiresOwnerAcknowledgement,
    DateTimeOffset? AcknowledgedAt);
