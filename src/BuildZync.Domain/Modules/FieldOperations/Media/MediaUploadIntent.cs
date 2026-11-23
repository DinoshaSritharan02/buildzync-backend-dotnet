namespace BuildZync.Domain.Modules.FieldOperations.Media;

/// <summary>
/// Upload intent before object commit / evidence submit (M5-02).
/// Retries increment <see cref="AttemptCount"/> without creating task evidence.
/// </summary>
public sealed record MediaUploadIntent(
    Guid Id,
    Guid ProjectId,
    Guid? TaskId,
    Guid UploadedByUserId,
    string IntendedMimeType,
    long IntendedSizeBytes,
    MediaUploadIntentStatus Status,
    int AttemptCount,
    DateTimeOffset CreatedAt,
    Guid? CompletedFileAssetId = null);
