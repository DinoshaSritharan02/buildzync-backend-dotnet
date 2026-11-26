namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>Create a private evidence upload intent (upload retries do not submit evidence).</summary>
public sealed record MediaUploadSessionRequest(
    Guid? TaskId,
    string MimeType,
    long SizeBytes);
