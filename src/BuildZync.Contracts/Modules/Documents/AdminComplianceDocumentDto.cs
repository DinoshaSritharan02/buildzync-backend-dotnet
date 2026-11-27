namespace BuildZync.Contracts.Modules.Documents;

/// <summary>Admin compliance-doc row (municipal permits) — metadata only, no ObjectKey.</summary>
public sealed record AdminComplianceDocumentDto(
    Guid DocumentId,
    Guid ProjectId,
    string Title,
    string DocCode,
    string Category,
    string LifecycleStatus,
    string OwnerPublicationStatus,
    string CurrentRevisionLabel);
