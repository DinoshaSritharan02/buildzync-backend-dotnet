namespace BuildZync.Domain.Modules.FieldOperations.Media;

/// <summary>
/// Private object metadata (DB v3.2 T87). <see cref="ObjectKey"/> is never a public URL.
/// </summary>
public sealed record FileAsset(
    Guid Id,
    Guid? ProjectId,
    Guid? OrganisationId,
    Guid UploadedByUserId,
    string ObjectKey,
    string MimeType,
    long SizeBytes,
    string Sha256,
    FileAccessClass AccessClass,
    FileStorageState StorageState,
    DateTimeOffset CreatedAt);
