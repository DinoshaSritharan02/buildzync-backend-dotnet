namespace BuildZync.Contracts.Modules.Documents;

/// <summary>Owner-visible published revision row (no ObjectKey).</summary>
public sealed record OwnerDocumentRevisionDto(
    Guid RevisionId,
    Guid DocumentId,
    string RevisionCode,
    string ReviewState,
    string PublicationState,
    DateTimeOffset? PublishedAt,
    DateTimeOffset? AcknowledgedAt);
