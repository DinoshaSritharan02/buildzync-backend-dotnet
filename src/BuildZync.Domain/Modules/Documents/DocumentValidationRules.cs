namespace BuildZync.Domain.Modules.Documents;

/// <summary>File type/size guards for controlled drawings/documents (M6-05).</summary>
public static class DocumentValidationRules
{
    public const long MaxDocumentBytes = 50 * 1024 * 1024; // 50 MiB

    private static readonly HashSet<string> AllowedMimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "application/pdf",
        "image/jpeg",
        "image/png",
        "image/webp",
        "application/vnd.ms-excel",
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
    };

    public static DocumentsResult<(string MimeType, long SizeBytes)> Validate(
        string mimeType,
        long sizeBytes)
    {
        if (string.IsNullOrWhiteSpace(mimeType) || !AllowedMimeTypes.Contains(mimeType.Trim()))
        {
            return DocumentsResult<(string, long)>.Fail(
                DocumentsErrorCode.ValidationFailed,
                $"MIME type '{mimeType}' is not allowed for project documents.");
        }

        if (sizeBytes <= 0)
        {
            return DocumentsResult<(string, long)>.Fail(
                DocumentsErrorCode.ValidationFailed,
                "size_bytes must be greater than zero.");
        }

        if (sizeBytes > MaxDocumentBytes)
        {
            return DocumentsResult<(string, long)>.Fail(
                DocumentsErrorCode.ValidationFailed,
                $"size_bytes {sizeBytes} exceeds max {MaxDocumentBytes}.");
        }

        return DocumentsResult<(string, long)>.Ok((mimeType.Trim(), sizeBytes));
    }

    public static DocumentsResult<string> ValidatePrivateObjectKey(string objectKey)
    {
        if (string.IsNullOrWhiteSpace(objectKey) ||
            objectKey.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            objectKey.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return DocumentsResult<string>.Fail(
                DocumentsErrorCode.PublicUrlForbidden,
                "object_key must be a private storage key, not a public URL.");
        }

        return DocumentsResult<string>.Ok(objectKey.Trim());
    }
}
