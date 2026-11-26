namespace BuildZync.Contracts.Modules.Documents;

/// <summary>Immutable new revision on an existing document (upload ≠ publish).</summary>
public sealed record DocumentRevisionCreateRequest(
    string RevisionCode,
    string ObjectKey,
    string MimeType,
    long SizeBytes,
    string? Title = null,
    bool? RequiresOwnerAcknowledgement = null);
