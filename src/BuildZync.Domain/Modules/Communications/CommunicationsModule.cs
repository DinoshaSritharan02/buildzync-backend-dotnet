namespace BuildZync.Domain.Modules.Communications;

/// <summary>
/// Project chat and notification outbox for Active Project (M6).
/// M6-16: <see cref="ProjectChatService"/> / <see cref="NotificationOutboxService"/> —
/// authorised membership, append-only messages/revisions, ordered history, idempotent outbox retries.
/// </summary>
public static class CommunicationsModule
{
    public const string Name = "Communications";
    public const string OwnerDeveloper = "Dev2";
}
