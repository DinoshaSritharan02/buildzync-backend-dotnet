namespace BuildZync.Domain.Modules.Documents;

/// <summary>Controlled project document header (DB v3.2 T38). Revisions are immutable children.</summary>
public sealed record ProjectDocument(
    Guid Id,
    Guid ProjectId,
    DocumentCategory Category,
    string Title,
    string DocCode,
    string CurrentRevisionLabel,
    DocumentLifecycleStatus Status,
    Guid UploadedByUserId,
    bool RequiresOwnerAcknowledgement,
    DateTimeOffset? AcknowledgedByOwnerAt,
    OwnerPublicationStatus OwnerPublicationStatus,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);
