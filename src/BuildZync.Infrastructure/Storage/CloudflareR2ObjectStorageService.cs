using System.Net;
using System.Security.Cryptography;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using BuildZync.Application.Abstractions;

namespace BuildZync.Infrastructure.Storage;

/// <summary>
/// Cloudflare R2 (S3 API compatible) implementation generating short-lived presigned
/// PUT/GET URLs and verifying uploaded PDF bytes server-side before activating <c>FileAsset</c> rows.
/// </summary>
public sealed class CloudflareR2ObjectStorageService : IObjectStorageService, IDisposable
{
    private static readonly byte[] PdfMagicHeader = "%PDF-"u8.ToArray();

    private readonly IAmazonS3 s3Client;

    public CloudflareR2ObjectStorageService(CloudflareR2Options options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!options.IsConfigured)
        {
            throw new InvalidOperationException("Cloudflare R2 options are incomplete.");
        }

        Options = options;
        var config = new AmazonS3Config
        {
            ServiceURL = options.ResolvedEndpoint,
            ForcePathStyle = true,
            AuthenticationRegion = string.IsNullOrWhiteSpace(options.Region) ? "auto" : options.Region.Trim(),
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
            ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED
        };

        var credentials = new BasicAWSCredentials(options.AccessKeyId.Trim(), options.SecretAccessKey.Trim());
        s3Client = new AmazonS3Client(credentials, config);
    }

    internal CloudflareR2ObjectStorageService(CloudflareR2Options options, IAmazonS3 s3Client)
    {
        Options = options;
        this.s3Client = s3Client;
    }

    public string ProviderName => "CloudflareR2";

    public bool IsRemotePresign => true;

    public CloudflareR2Options Options { get; }

    public async Task<PresignedUploadResult> CreatePresignedUploadAsync(
        PresignedUploadRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var expiresAt = DateTimeOffset.UtcNow.Add(request.Expiry);

        var presignReq = new GetPreSignedUrlRequest
        {
            BucketName = Options.BucketName.Trim(),
            Key = request.ObjectKey,
            Verb = HttpVerb.PUT,
            Expires = expiresAt.UtcDateTime,
            ContentType = request.MimeType,
            Protocol = Protocol.HTTPS
        };

        var url = await s3Client.GetPreSignedURLAsync(presignReq);
        return new PresignedUploadResult(
            UploadUrl: url,
            UploadMethod: "PUT",
            RequiredHeaders: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Content-Type"] = request.MimeType
            },
            ExpiresAtUtc: expiresAt,
            ProviderName: ProviderName);
    }

    public async Task<PresignedDownloadResult> CreatePresignedDownloadAsync(
        PresignedDownloadRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var expiresAt = DateTimeOffset.UtcNow.Add(request.Expiry);
        var dispositionType = request.Inline ? "inline" : "attachment";
        var safeFileName = SanitizeAsciiHeaderFileName(request.FileName);

        var presignReq = new GetPreSignedUrlRequest
        {
            BucketName = Options.BucketName.Trim(),
            Key = request.ObjectKey,
            Verb = HttpVerb.GET,
            Expires = expiresAt.UtcDateTime,
            Protocol = Protocol.HTTPS,
            ResponseHeaderOverrides = new ResponseHeaderOverrides
            {
                ContentType = request.MimeType,
                ContentDisposition = $"{dispositionType}; filename=\"{safeFileName}\""
            }
        };

        var url = await s3Client.GetPreSignedURLAsync(presignReq);
        return new PresignedDownloadResult(
            DownloadUrl: url,
            ExpiresAtUtc: expiresAt,
            ProviderName: ProviderName);
    }

    public async Task<StoredObjectVerification> VerifyAndInspectObjectAsync(
        string objectKey,
        string expectedMimeType,
        long maxSizeBytes,
        CancellationToken cancellationToken = default)
    {
        GetObjectMetadataResponse meta;
        try
        {
            meta = await s3Client.GetObjectMetadataAsync(
                new GetObjectMetadataRequest
                {
                    BucketName = Options.BucketName.Trim(),
                    Key = objectKey
                },
                cancellationToken);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return new StoredObjectVerification(false, 0, null, false, "Object was not uploaded to Cloudflare R2.");
        }

        if (meta.ContentLength <= 0)
        {
            return new StoredObjectVerification(false, 0, null, false, "Uploaded file in Cloudflare R2 is empty.");
        }

        if (meta.ContentLength > maxSizeBytes)
        {
            return new StoredObjectVerification(false, meta.ContentLength, null, false, $"Uploaded file exceeds maximum allowed size ({maxSizeBytes} bytes).");
        }

        var requiresPdfHeader = string.Equals(expectedMimeType, "application/pdf", StringComparison.OrdinalIgnoreCase);

        using var obj = await s3Client.GetObjectAsync(
            new GetObjectRequest
            {
                BucketName = Options.BucketName.Trim(),
                Key = objectKey
            },
            cancellationToken);

        await using var stream = obj.ResponseStream;
        var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        var headerProbe = new byte[PdfMagicHeader.Length];
        var headerBytesRead = 0;
        long totalRead = 0;

        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                break;
            }

            if (headerBytesRead < headerProbe.Length)
            {
                var toCopy = Math.Min(read, headerProbe.Length - headerBytesRead);
                Array.Copy(buffer, 0, headerProbe, headerBytesRead, toCopy);
                headerBytesRead += toCopy;
            }

            totalRead += read;
            if (totalRead > maxSizeBytes)
            {
                return new StoredObjectVerification(false, totalRead, null, false, $"Uploaded file exceeds maximum allowed size ({maxSizeBytes} bytes).");
            }

            sha.AppendData(buffer, 0, read);
        }

        var pdfValid = !requiresPdfHeader
            || (headerBytesRead >= PdfMagicHeader.Length
                && headerProbe.AsSpan().SequenceEqual(PdfMagicHeader));

        if (!pdfValid)
        {
            return new StoredObjectVerification(true, totalRead, null, false, "Uploaded file does not start with valid PDF signature (%PDF-).");
        }

        var digest = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
        return new StoredObjectVerification(true, totalRead, digest, true);
    }

    public async Task<byte[]?> TryReadBytesAsync(string objectKey, CancellationToken cancellationToken = default)
    {
        try
        {
            using var obj = await s3Client.GetObjectAsync(
                new GetObjectRequest
                {
                    BucketName = Options.BucketName.Trim(),
                    Key = objectKey
                },
                cancellationToken);
            await using var ms = new MemoryStream();
            await obj.ResponseStream.CopyToAsync(ms, cancellationToken);
            return ms.ToArray();
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task PutBytesAsync(
        string objectKey,
        byte[] content,
        string mimeType,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        await using var ms = new MemoryStream(content, writable: false);
        await s3Client.PutObjectAsync(
            new PutObjectRequest
            {
                BucketName = Options.BucketName.Trim(),
                Key = objectKey,
                InputStream = ms,
                ContentType = mimeType,
                DisablePayloadSigning = true,
                DisableDefaultChecksumValidation = true
            },
            cancellationToken);
    }

    public Task DeleteObjectAsync(string objectKey, CancellationToken cancellationToken = default) =>
        s3Client.DeleteObjectAsync(
            new DeleteObjectRequest
            {
                BucketName = Options.BucketName.Trim(),
                Key = objectKey
            },
            cancellationToken);

    public string CreateSignedLocalToken(string fileAssetId, string operation, DateTimeOffset expiresAtUtc) => string.Empty;

    public bool ValidateSignedLocalToken(string fileAssetId, string operation, long expUnixSeconds, string signature) => false;

    public void Dispose() => s3Client.Dispose();

    private static string SanitizeAsciiHeaderFileName(string raw)
    {
        var baseName = Path.GetFileName(raw ?? "document.pdf").Trim();
        if (string.IsNullOrWhiteSpace(baseName))
        {
            return "document.pdf";
        }

        Span<char> chars = stackalloc char[Math.Min(baseName.Length, 128)];
        var len = 0;
        foreach (var ch in baseName.AsSpan(0, chars.Length))
        {
            chars[len++] = char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-' or '_' or ' ' ? ch : '_';
        }

        return new string(chars[..len]);
    }
}
