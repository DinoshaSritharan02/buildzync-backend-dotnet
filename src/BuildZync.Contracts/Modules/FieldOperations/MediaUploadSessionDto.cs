namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>Upload intent receipt — never includes a public URL.</summary>
public sealed record MediaUploadSessionDto(
    Guid IntentId,
    Guid ProjectId,
    Guid? TaskId,
    string MimeType,
    long SizeBytes,
    string Status,
    int AttemptCount);
