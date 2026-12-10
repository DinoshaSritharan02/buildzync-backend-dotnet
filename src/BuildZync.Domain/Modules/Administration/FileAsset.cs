namespace BuildZync.Domain.Modules.Administration;

public class FileAsset
{
    public required string Id { get; set; }

    public string? ProjectId { get; set; }

    public string? OrgId { get; set; }

    public required string UploadedByUserId { get; set; }

    public required string ObjectKey { get; set; }

    public required string MimeType { get; set; }

    public long SizeBytes { get; set; }

    public required string Sha256 { get; set; }

    public required string AccessClass { get; set; }

    public required string StorageState { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
