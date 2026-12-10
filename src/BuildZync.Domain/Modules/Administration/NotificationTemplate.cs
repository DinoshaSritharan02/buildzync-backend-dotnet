namespace BuildZync.Domain.Modules.Administration;

public class NotificationTemplate
{
    public required string Id { get; set; }

    public required string TemplateKey { get; set; }

    public required string Channel { get; set; }

    public required string Locale { get; set; }

    public int VersionNo { get; set; } = 1;

    public string? SubjectTemplate { get; set; }

    public required string BodyTemplate { get; set; }

    public bool IsPublished { get; set; } = false;

    public DateTimeOffset CreatedAt { get; set; }
}
