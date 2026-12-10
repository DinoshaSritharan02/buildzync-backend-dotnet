namespace BuildZync.Domain.Modules.FieldOperations.Media;

/// <summary>File type / size guards for evidence media intents (M5-02).</summary>
public static class MediaValidationRules
{
    public const long MaxEvidenceBytes = 15 * 1024 * 1024; // 15 MiB

    private static readonly HashSet<string> AllowedMimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg",
        "image/png",
        "image/webp",
        "application/pdf"
    };

    public static MediaResult<(string MimeType, long SizeBytes)> Validate(
        string mimeType,
        long sizeBytes)
    {
        if (string.IsNullOrWhiteSpace(mimeType) || !AllowedMimeTypes.Contains(mimeType.Trim()))
        {
            return MediaResult<(string, long)>.Fail(
                MediaErrorCode.InvalidFileType,
                $"MIME type '{mimeType}' is not allowed for evidence media.");
        }

        if (sizeBytes <= 0)
        {
            return MediaResult<(string, long)>.Fail(
                MediaErrorCode.FileTooLarge,
                "size_bytes must be greater than zero.");
        }

        if (sizeBytes > MaxEvidenceBytes)
        {
            return MediaResult<(string, long)>.Fail(
                MediaErrorCode.FileTooLarge,
                $"size_bytes {sizeBytes} exceeds max {MaxEvidenceBytes}.");
        }

        return MediaResult<(string, long)>.Ok((mimeType.Trim(), sizeBytes));
    }

    public static bool IsAllowedMimeType(string mimeType) =>
        !string.IsNullOrWhiteSpace(mimeType) && AllowedMimeTypes.Contains(mimeType.Trim());
}
