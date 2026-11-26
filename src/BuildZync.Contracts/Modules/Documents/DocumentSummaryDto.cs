namespace BuildZync.Contracts.Modules.Documents;

/// <summary>
/// Project document summary for member reads. ObjectKey never included.
/// Owner list uses <see cref="OwnerPublishedDocumentDto"/> instead.
/// </summary>
public sealed record DocumentSummaryDto(
    Guid DocumentId,
    Guid ProjectId,
    string Title,
    string DocCode,
    string Category,
    string CurrentRevisionLabel,
    string OwnerPublicationStatus,
    bool RequiresOwnerAcknowledgement,
    DateTimeOffset? AcknowledgedAt);
