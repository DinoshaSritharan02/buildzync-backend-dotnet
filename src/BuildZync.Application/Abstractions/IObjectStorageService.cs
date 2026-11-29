namespace BuildZync.Application.Abstractions;

/// <summary>
/// Configuration for Cloudflare R2 (S3-compatible) private object storage.
/// </summary>
public sealed class CloudflareR2Options
{
    public const string SectionName = "BuildZync:Storage:R2";

    public bool? Enabled { get; set; }

    public string AccountId { get; set; } = string.Empty;

    public string BucketName { get; set; } = string.Empty;

    public string Endpoint { get; set; } = string.Empty;

    public string AccessKeyId { get; set; } = string.Empty;

    public string SecretAccessKey { get; set; } = string.Empty;

    public string Region { get; set; } = "auto";

    public int PresignUploadExpirySeconds { get; set; } = 600;

    public int PresignDownloadExpirySeconds { get; set; } = 300;

    public long MaxPdfSizeBytes { get; set; } = 25L * 1024L * 1024L;

    public long MaxImageSizeBytes { get; set; } = 10L * 1024L * 1024L;

    public bool IsConfigured =>
        (Enabled ?? true)
        && !string.IsNullOrWhiteSpace(BucketName)
        && !string.IsNullOrWhiteSpace(AccessKeyId)
        && !string.IsNullOrWhiteSpace(SecretAccessKey)
        && (!string.IsNullOrWhiteSpace(Endpoint) || !string.IsNullOrWhiteSpace(AccountId));

    public string ResolvedEndpoint =>
        !string.IsNullOrWhiteSpace(Endpoint)
            ? Endpoint.Trim().TrimEnd('/')
            : string.IsNullOrWhiteSpace(AccountId)
                ? string.Empty
                : $"https://{AccountId.Trim()}.r2.cloudflarestorage.com";
}

public sealed record PresignedUploadRequest(
    string FileAssetId,
    string ObjectKey,
    string MimeType,
    long ExpectedSizeBytes,
    TimeSpan Expiry);

public sealed record PresignedUploadResult(
    string UploadUrl,
    string UploadMethod,
    IReadOnlyDictionary<string, string> RequiredHeaders,
    DateTimeOffset ExpiresAtUtc,
    string ProviderName);

public sealed record PresignedDownloadRequest(
    string FileAssetId,
    string ObjectKey,
    string FileName,
    string MimeType,
    bool Inline,
    TimeSpan Expiry);

public sealed record PresignedDownloadResult(
    string DownloadUrl,
    DateTimeOffset ExpiresAtUtc,
    string ProviderName);

public sealed record StoredObjectVerification(
    bool Exists,
    long SizeBytes,
    string? Sha256Hex,
    bool PdfHeaderValid,
    string? FailureReason = null);

/// <summary>
/// Private object storage abstraction supporting Cloudflare R2 presigned URLs
/// with a signed local development fallback when R2 credentials are unset.
/// </summary>
public interface IObjectStorageService
{
    string ProviderName { get; }

    bool IsRemotePresign { get; }

    CloudflareR2Options Options { get; }

    Task<PresignedUploadResult> CreatePresignedUploadAsync(
        PresignedUploadRequest request,
        CancellationToken cancellationToken = default);

    Task<PresignedDownloadResult> CreatePresignedDownloadAsync(
        PresignedDownloadRequest request,
        CancellationToken cancellationToken = default);

    Task<StoredObjectVerification> VerifyAndInspectObjectAsync(
        string objectKey,
        string expectedMimeType,
        long maxSizeBytes,
        CancellationToken cancellationToken = default);

    Task<byte[]?> TryReadBytesAsync(
        string objectKey,
        CancellationToken cancellationToken = default);

    Task PutBytesAsync(
        string objectKey,
        byte[] content,
        string mimeType,
        CancellationToken cancellationToken = default);

    Task DeleteObjectAsync(
        string objectKey,
        CancellationToken cancellationToken = default);

    string CreateSignedLocalToken(string fileAssetId, string operation, DateTimeOffset expiresAtUtc);

    bool ValidateSignedLocalToken(string fileAssetId, string operation, long expUnixSeconds, string signature);
}
