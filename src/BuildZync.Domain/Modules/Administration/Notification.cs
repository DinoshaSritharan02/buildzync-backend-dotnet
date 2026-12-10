namespace BuildZync.Domain.Modules.Administration;

public class Notification
{
    public required string Id { get; set; }

    public required string RecipientUserId { get; set; }

    public required string Category { get; set; }

    public required string Title { get; set; }

    public required string Body { get; set; }

    public string? DeepLinkRoute { get; set; }

    public bool IsRead { get; set; } = false;

    public DateTimeOffset? ReadAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string? ProjectId { get; set; }

    public string? SourceEntityType { get; set; }

    public string? SourceEntityId { get; set; }
}
