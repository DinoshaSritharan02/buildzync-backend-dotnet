namespace BuildZync.Domain.Modules.Administration;

public class PolicyHelpDoc
{
    public required string Id { get; set; }

    public required string Slug { get; set; }

    public required string Title { get; set; }

    public required string Category { get; set; }

    public string TargetPortal { get; set; } = "All";

    public string Locale { get; set; } = "en";

    public required string MarkdownContent { get; set; }

    public required string Version { get; set; }

    public bool IsPublished { get; set; } = true;

    public required string LastUpdatedByAdminId { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
