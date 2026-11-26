using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Communications;

namespace BuildZync.Application.Abstractions;

/// <summary>Project chat store port for Active Project HTTP.</summary>
public interface IChatWorkspace
{
    Task<IReadOnlyList<ProjectChatThread>> ListThreadsAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    Task<ProjectChatThread?> GetThreadAsync(
        Guid projectId,
        Guid threadId,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ChatThreadMembership>> ListMembershipsAsync(
        Guid threadId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProjectChatMessage>> ListMessagesAsync(
        Guid threadId,
        CancellationToken cancellationToken = default);

    void SaveThread(ProjectChatThread thread, ChatThreadMembership membership);

    void SaveMembership(ChatThreadMembership membership);

    void SaveMessage(ProjectChatMessage message, IReadOnlyList<NotificationOutboxEntry> outbox);

    Task<IReadOnlyList<NotificationOutboxEntry>> ListOutboxAsync(
        Guid projectId,
        CancellationToken cancellationToken = default);

    Task<NotificationOutboxEntry?> GetOutboxEntryAsync(
        Guid entryId,
        CancellationToken cancellationToken = default);

    void SaveOutboxEntry(NotificationOutboxEntry entry);
}
