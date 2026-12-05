using BuildZync.Domain.Modules.FieldOperations.Media;

namespace BuildZync.Application.Abstractions;

public enum StorageProviderStatus
{
    Succeeded,
    Unavailable,
    Unauthorized,
    InvalidRequest,
    TimedOut,
    Failed
}

public sealed record StorageUploadGrantRequest(
    Guid IntentId,
    Guid ProjectId,
    Guid? OrganisationId,
    Guid UploadedByUserId,
    string ObjectKey,
    string MimeType,
    long SizeBytes,
    FileAccessClass AccessClass,
    TimeSpan Ttl);

public sealed record StorageUploadGrant(
    string ObjectKey,
    DateTimeOffset ExpiresAtUtc,
    IReadOnlyDictionary<string, string> RequiredHeaders,
    string ProviderMode);

public sealed record StorageDownloadGrantRequest(
    Guid FileAssetId,
    Guid ProjectId,
    Guid? OrganisationId,
    Guid ActorUserId,
    string ObjectKey,
    FileAccessClass AccessClass,
    TimeSpan Ttl);

public sealed record StorageDownloadGrant(
    Guid FileAssetId,
    string ObjectKey,
    DateTimeOffset ExpiresAtUtc,
    string Purpose,
    string ProviderMode);

public sealed record StorageObjectMetadata(
    string ObjectKey,
    long SizeBytes,
    string Sha256Hex,
    string MimeType);

public sealed record StorageProviderResult<T>(
    StorageProviderStatus Status,
    T? Value,
    string? FailureCode,
    string Message)
{
    public bool Succeeded => Status == StorageProviderStatus.Succeeded && Value is not null;

    public static StorageProviderResult<T> Ok(T value) =>
        new(StorageProviderStatus.Succeeded, value, null, "Storage operation completed.");

    public static StorageProviderResult<T> Fail(StorageProviderStatus status, string failureCode, string message) =>
        new(status, default, failureCode, message);
}

/// <summary>
/// Private object-storage boundary (M5-14). Never exposes public bucket URLs;
/// unconfigured providers fail closed until ops storage credentials are approved.
/// </summary>
public interface IObjectStorageProvider
{
    string Mode { get; }

    bool IsConfigured { get; }

    Task<StorageProviderResult<StorageUploadGrant>> IssueUploadGrantAsync(
        StorageUploadGrantRequest request,
        CancellationToken cancellationToken = default);

    Task<StorageProviderResult<StorageDownloadGrant>> IssueDownloadGrantAsync(
        StorageDownloadGrantRequest request,
        CancellationToken cancellationToken = default);

    Task<StorageProviderResult<StorageObjectMetadata>> HeadObjectAsync(
        string objectKey,
        CancellationToken cancellationToken = default);
}
