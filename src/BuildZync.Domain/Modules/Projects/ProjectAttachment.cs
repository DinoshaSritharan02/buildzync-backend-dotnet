namespace BuildZync.Domain.Modules.Projects;

public class ProjectAttachment
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public required string UploaderUserId { get; set; }

    public required string FileName { get; set; }

    public string? FileUrl { get; set; }

    public long FileSizeBytes { get; set; }

    public required string MimeType { get; set; }

    public required string Category { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string? FileAssetId { get; set; }
}
