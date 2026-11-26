namespace BuildZync.Contracts.Modules.Documents;

/// <summary>Provisional PM document register/revise request (upload ≠ publish).</summary>
public sealed record DocumentRegisterRequest(
    string Title,
    string DocCode,
    string Category,
    string RevisionCode,
    string ObjectKey,
    string MimeType,
    long SizeBytes,
    bool RequiresOwnerAcknowledgement);
