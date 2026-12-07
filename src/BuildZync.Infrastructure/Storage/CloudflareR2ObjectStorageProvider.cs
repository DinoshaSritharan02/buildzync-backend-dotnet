using BuildZync.Application.Abstractions;
using BuildZync.Domain.Modules.FieldOperations.Media;

namespace BuildZync.Infrastructure.Storage;

/// <summary>
/// Configured <see cref="IObjectStorageProvider"/> implementation delegating presigned grants and object head
/// inspection to the configured <see cref="IObjectStorageService"/> (Cloudflare R2).
/// </summary>
public sealed class CloudflareR2ObjectStorageProvider(
    CloudflareR2Options options,
    IObjectStorageService storageService) : IObjectStorageProvider
{
    public string Mode => storageService.ProviderName;

    public bool IsConfigured => options.IsConfigured;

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

        return IssueUploadCoreAsync(request, cancellationToken);
    }

    private async Task<StorageProviderResult<StorageUploadGrant>> IssueUploadCoreAsync(
        StorageUploadGrantRequest request,
        CancellationToken cancellationToken)
    {
        var presigned = await storageService.CreatePresignedUploadAsync(
            new PresignedUploadRequest(
                FileAssetId: request.IntentId.ToString("D"),
                ObjectKey: request.ObjectKey,
                MimeType: request.MimeType,
                ExpectedSizeBytes: request.SizeBytes,
                Expiry: request.Ttl),
            cancellationToken);

        return StorageProviderResult<StorageUploadGrant>.Ok(new StorageUploadGrant(
            ObjectKey: request.ObjectKey,
            ExpiresAtUtc: presigned.ExpiresAtUtc,
            RequiredHeaders: presigned.RequiredHeaders,
            ProviderMode: presigned.ProviderName));
    }

    public async Task<StorageProviderResult<StorageDownloadGrant>> IssueDownloadGrantAsync(
        StorageDownloadGrantRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);

        var keyCheck = EvidenceMediaService.ValidatePrivateObjectKey(request.ObjectKey);
        if (!keyCheck.IsSuccess)
        {
            return StorageProviderResult<StorageDownloadGrant>.Fail(
                StorageProviderStatus.InvalidRequest,
                keyCheck.Error!.Code,
                keyCheck.Error.Message);
        }

        var presigned = await storageService.CreatePresignedDownloadAsync(
            new PresignedDownloadRequest(
                FileAssetId: request.FileAssetId.ToString("D"),
                ObjectKey: request.ObjectKey,
                FileName: Path.GetFileName(request.ObjectKey),
                MimeType: "application/octet-stream",
                Inline: false,
                Expiry: request.Ttl),
            cancellationToken);

        return StorageProviderResult<StorageDownloadGrant>.Ok(new StorageDownloadGrant(
            FileAssetId: request.FileAssetId,
            ObjectKey: request.ObjectKey,
            ExpiresAtUtc: presigned.ExpiresAtUtc,
            Purpose: "authorized-download",
            ProviderMode: presigned.ProviderName));
    }

    public async Task<StorageProviderResult<StorageObjectMetadata>> HeadObjectAsync(
        string objectKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var keyCheck = EvidenceMediaService.ValidatePrivateObjectKey(objectKey);
        if (!keyCheck.IsSuccess)
        {
            return StorageProviderResult<StorageObjectMetadata>.Fail(
                StorageProviderStatus.InvalidRequest,
                keyCheck.Error!.Code,
                keyCheck.Error.Message);
        }

        var verified = await storageService.VerifyAndInspectObjectAsync(
            objectKey,
            "application/octet-stream",
            options.MaxPdfSizeBytes,
            cancellationToken);

        if (!verified.Exists)
        {
            return StorageProviderResult<StorageObjectMetadata>.Fail(
                StorageProviderStatus.Failed,
                "OBJECT_NOT_FOUND",
                verified.FailureReason ?? "Object not found.");
        }

        return StorageProviderResult<StorageObjectMetadata>.Ok(new StorageObjectMetadata(
            ObjectKey: objectKey,
            SizeBytes: verified.SizeBytes,
            Sha256Hex: verified.Sha256Hex ?? string.Empty,
            MimeType: "application/octet-stream"));
    }
}
