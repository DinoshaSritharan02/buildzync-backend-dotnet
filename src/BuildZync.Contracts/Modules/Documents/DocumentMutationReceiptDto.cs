namespace BuildZync.Contracts.Modules.Documents;

/// <summary>Receipt after document register/publish/acknowledge.</summary>
public sealed record DocumentMutationReceiptDto(
    Guid DocumentId,
    Guid ProjectId,
    Guid RevisionId,
    string DocCode,
    string RevisionLabel,
    string OwnerPublicationStatus,
    string RevisionPublicationState,
    string ReviewState,
    DateTimeOffset? PublishedAt,
    DateTimeOffset? AcknowledgedAt);
