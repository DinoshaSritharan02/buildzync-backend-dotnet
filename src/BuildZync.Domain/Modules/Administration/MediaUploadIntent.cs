namespace BuildZync.Domain.Modules.Administration;

public class MediaUploadIntent
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public string? OrgId { get; set; }

    public string? TaskId { get; set; }

    public required string UploadedByUserId { get; set; }

    public required string IntendedMimeType { get; set; }

    public long IntendedSizeBytes { get; set; }

    public required string Status { get; set; }

    public int AttemptCount { get; set; } = 1;

    public string? CompletedFileAssetId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
