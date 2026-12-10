namespace BuildZync.Domain.Modules.Commercial;

public class DocumentRevision
{
    public required string Id { get; set; }

    public required string DocumentId { get; set; }

    public required string ProjectId { get; set; }

    public required string RevisionCode { get; set; }

    public required string FileAssetId { get; set; }

    public required string UploadedByUserId { get; set; }

    public required string ReviewState { get; set; }

    public string PublicationState { get; set; } = "Internal";

    public string? PublishedByPmUserId { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    public DateTimeOffset? AcknowledgedByOwnerAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
