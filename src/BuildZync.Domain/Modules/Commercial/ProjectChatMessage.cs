namespace BuildZync.Domain.Modules.Commercial;

public class ProjectChatMessage
{
    public required string Id { get; set; }

    public required string ThreadId { get; set; }

    public required string ProjectId { get; set; }

    public required string SenderUserId { get; set; }

    public required string BodyText { get; set; }

    public string? SourceLocale { get; set; }

    public string? AiTranslationJson { get; set; }

    public string? ClientMetaJson { get; set; }

    public string? AttachmentFileId { get; set; }

    public DateTimeOffset SentAt { get; set; }
}
