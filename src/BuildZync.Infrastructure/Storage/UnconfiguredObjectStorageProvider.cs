using BuildZync.Application.Abstractions;
using BuildZync.Domain.Modules.FieldOperations.Media;

namespace BuildZync.Infrastructure.Storage;

/// <summary>
/// Fail-closed object storage provider used when private object storage credentials/buckets
/// are not yet approved or configured. Rejects invalid keys before failing closed.
/// </summary>
public sealed class UnconfiguredObjectStorageProvider : IObjectStorageProvider
{
    public string Mode => "storage-unconfigured";

    public bool IsConfigured => false;

    public Task<StorageProviderResult<StorageUploadGrant>> IssueUploadGrantAsync(
        StorageUploadGrantRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);

        var keyCheck = EvidenceMediaService.ValidateNamespacedObjectKey(
            request.ObjectKey,
            request.ProjectId,
            request.OrganisationId,
            request.AccessClass);
        if (!keyCheck.IsSuccess)
        {
            return Task.FromResult(StorageProviderResult<StorageUploadGrant>.Fail(
                StorageProviderStatus.InvalidRequest,
                keyCheck.Error!.Code,
                keyCheck.Error.Message));
        }

        var validation = MediaValidationRules.Validate(request.MimeType, request.SizeBytes);
        if (!validation.IsSuccess)
        {
            return Task.FromResult(StorageProviderResult<StorageUploadGrant>.Fail(
                StorageProviderStatus.InvalidRequest,
                validation.Error!.Code,
                validation.Error.Message));
        }

        return Task.FromResult(StorageProviderResult<StorageUploadGrant>.Fail(
            StorageProviderStatus.Unavailable,
            "STORAGE_PROVIDER_UNCONFIGURED",
            "Private object storage provider is not configured on this host."));
    }

    public Task<StorageProviderResult<StorageDownloadGrant>> IssueDownloadGrantAsync(
        StorageDownloadGrantRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);

        var keyCheck = EvidenceMediaService.ValidatePrivateObjectKey(request.ObjectKey);
        if (!keyCheck.IsSuccess)
        {
            return Task.FromResult(StorageProviderResult<StorageDownloadGrant>.Fail(
                StorageProviderStatus.InvalidRequest,
                keyCheck.Error!.Code,
                keyCheck.Error.Message));
        }

        return Task.FromResult(StorageProviderResult<StorageDownloadGrant>.Fail(
            StorageProviderStatus.Unavailable,
            "STORAGE_PROVIDER_UNCONFIGURED",
            "Private object storage provider is not configured on this host."));
    }

    public Task<StorageProviderResult<StorageObjectMetadata>> HeadObjectAsync(
        string objectKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var keyCheck = EvidenceMediaService.ValidatePrivateObjectKey(objectKey);
        if (!keyCheck.IsSuccess)
        {
            return Task.FromResult(StorageProviderResult<StorageObjectMetadata>.Fail(
                StorageProviderStatus.InvalidRequest,
                keyCheck.Error!.Code,
                keyCheck.Error.Message));
        }

        return Task.FromResult(StorageProviderResult<StorageObjectMetadata>.Fail(
            StorageProviderStatus.Unavailable,
            "STORAGE_PROVIDER_UNCONFIGURED",
            "Private object storage provider is not configured on this host."));
    }
}
