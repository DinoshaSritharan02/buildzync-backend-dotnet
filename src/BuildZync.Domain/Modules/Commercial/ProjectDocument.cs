namespace BuildZync.Domain.Modules.Commercial;

public class ProjectDocument
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public required string Category { get; set; }

    public required string Title { get; set; }

    public required string DocCode { get; set; }

    public string CurrentRevision { get; set; } = "Rev-01";

    public string? FileUrl { get; set; }

    public string Status { get; set; } = "Current";

    public required string UploadedByUserId { get; set; }

    public bool RequiresOwnerAcknowledgement { get; set; } = false;

    public DateTimeOffset? AcknowledgedByOwnerAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public string OwnerPublicationStatus { get; set; } = "Internal";
}
