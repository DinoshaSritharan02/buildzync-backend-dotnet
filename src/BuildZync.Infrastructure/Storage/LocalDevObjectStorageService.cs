using System.Security.Cryptography;
using System.Text;
using BuildZync.Application.Abstractions;

namespace BuildZync.Infrastructure.Storage;

/// <summary>
/// Signed local object store active only when Cloudflare R2 credentials are not configured.
/// Mirrors the exact Option 2 presigned PUT -> complete -> presigned GET contract locally and in automated E2E tests.
/// </summary>
public sealed class LocalDevObjectStorageService(CloudflareR2Options options) : IObjectStorageService
{
    private static readonly byte[] PdfMagicHeader = "%PDF-"u8.ToArray();

    private readonly string rootDir = Path.Combine(Path.GetTempPath(), "buildzync-local-objects");
    private readonly byte[] hmacSecret = RandomNumberGenerator.GetBytes(32);

    public string ProviderName => "LocalDevObjectStore";

    public bool IsRemotePresign => false;

    public CloudflareR2Options Options { get; } = options;

    public Task<PresignedUploadResult> CreatePresignedUploadAsync(
        PresignedUploadRequest request,
        CancellationToken cancellationToken = default)
    {
        var expiresAt = DateTimeOffset.UtcNow.Add(request.Expiry);
        var expUnix = expiresAt.ToUnixTimeSeconds();
        var sig = CreateSignedLocalToken(request.FileAssetId, "put", expiresAt);
        var url = $"/v1/files/dev-upload/{Uri.EscapeDataString(request.FileAssetId)}?exp={expUnix}&sig={sig}";

        return Task.FromResult(new PresignedUploadResult(
            UploadUrl: url,
            UploadMethod: "PUT",
            RequiredHeaders: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Content-Type"] = request.MimeType
            },
            ExpiresAtUtc: expiresAt,
            ProviderName: ProviderName));
    }

    public Task<PresignedDownloadResult> CreatePresignedDownloadAsync(
        PresignedDownloadRequest request,
        CancellationToken cancellationToken = default)
    {
        var expiresAt = DateTimeOffset.UtcNow.Add(request.Expiry);
        var expUnix = expiresAt.ToUnixTimeSeconds();
        var sig = CreateSignedLocalToken(request.FileAssetId, "get", expiresAt);
        var disposition = request.Inline ? "inline" : "attachment";
        var url = $"/v1/files/dev-download/{Uri.EscapeDataString(request.FileAssetId)}?exp={expUnix}&sig={sig}&disposition={disposition}&filename={Uri.EscapeDataString(request.FileName)}";

        return Task.FromResult(new PresignedDownloadResult(
            DownloadUrl: url,
            ExpiresAtUtc: expiresAt,
            ProviderName: ProviderName));
    }

    public async Task<StoredObjectVerification> VerifyAndInspectObjectAsync(
        string objectKey,
        string expectedMimeType,
        long maxSizeBytes,
        CancellationToken cancellationToken = default)
    {
        var path = ResolveDiskPath(objectKey);
        if (!File.Exists(path))
        {
            return new StoredObjectVerification(false, 0, null, false, "Uploaded object not found in storage.");
        }

        var bytes = await File.ReadAllBytesAsync(path, cancellationToken);
        if (bytes.Length == 0)
        {
            return new StoredObjectVerification(false, 0, null, false, "Uploaded file is empty.");
        }

        if (bytes.Length > maxSizeBytes)
        {
            return new StoredObjectVerification(false, bytes.Length, null, false, $"Uploaded file exceeds maximum allowed size ({maxSizeBytes} bytes).");
        }

        var requiresPdfHeader = string.Equals(expectedMimeType, "application/pdf", StringComparison.OrdinalIgnoreCase);
        var pdfValid = !requiresPdfHeader
            || (bytes.Length >= PdfMagicHeader.Length
                && bytes.AsSpan(0, PdfMagicHeader.Length).SequenceEqual(PdfMagicHeader));

        if (!pdfValid)
        {
            return new StoredObjectVerification(true, bytes.Length, null, false, "Uploaded file does not start with valid PDF signature (%PDF-).");
        }

        var digest = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        return new StoredObjectVerification(true, bytes.Length, digest, true);
    }

    public async Task<byte[]?> TryReadBytesAsync(string objectKey, CancellationToken cancellationToken = default)
    {
        var path = ResolveDiskPath(objectKey);
        return File.Exists(path) ? await File.ReadAllBytesAsync(path, cancellationToken) : null;
    }

    public async Task PutBytesAsync(
        string objectKey,
        byte[] content,
        string mimeType,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        Directory.CreateDirectory(rootDir);
        await File.WriteAllBytesAsync(ResolveDiskPath(objectKey), content, cancellationToken);
    }

    public Task DeleteObjectAsync(string objectKey, CancellationToken cancellationToken = default)
    {
        var path = ResolveDiskPath(objectKey);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    public string CreateSignedLocalToken(string fileAssetId, string operation, DateTimeOffset expiresAtUtc)
    {
        var payload = $"{operation}:{fileAssetId}:{expiresAtUtc.ToUnixTimeSeconds()}";
        var sig = HMACSHA256.HashData(hmacSecret, Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(sig).ToLowerInvariant();
    }

    public bool ValidateSignedLocalToken(string fileAssetId, string operation, long expUnixSeconds, string signature)
    {
        if (expUnixSeconds < DateTimeOffset.UtcNow.ToUnixTimeSeconds() || string.IsNullOrWhiteSpace(signature))
        {
            return false;
        }

        var expected = CreateSignedLocalToken(fileAssetId, operation, DateTimeOffset.FromUnixTimeSeconds(expUnixSeconds));
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expected),
            Encoding.UTF8.GetBytes(signature.Trim().ToLowerInvariant()));
    }

    private string ResolveDiskPath(string objectKey)
    {
        var hashKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(objectKey))).ToLowerInvariant();
        return Path.Combine(rootDir, $"{hashKey}.bin");
    }
}
