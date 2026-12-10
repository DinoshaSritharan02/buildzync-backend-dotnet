namespace BuildZync.Domain.Modules.Commercial;

public class ProjectChatThread
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public required string ThreadKind { get; set; }

    public required string Visibility { get; set; }

    public required string CreatedByUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
