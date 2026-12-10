namespace BuildZync.Domain.Modules.Communications;

public sealed record ChatPostResult(
    ProjectChatMessage Message,
    IReadOnlyList<NotificationOutboxEntry> OutboxEntries);
