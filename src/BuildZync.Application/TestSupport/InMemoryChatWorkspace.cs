using System.Collections.Concurrent;
using BuildZync.Application.Abstractions;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Communications;

namespace BuildZync.Application.TestSupport;

/// <summary>Process-local chat workspace for synthetic HTTP tests.</summary>
public sealed class InMemoryChatWorkspace : IChatWorkspace
{
    private readonly ConcurrentDictionary<Guid, ProjectChatThread> _threads;
    private readonly ConcurrentDictionary<string, ChatThreadMembership> _memberships;
    private readonly ConcurrentDictionary<Guid, ProjectChatMessage> _messages;
    private readonly ConcurrentDictionary<Guid, NotificationOutboxEntry> _outbox;

    public InMemoryChatWorkspace()
    {
        _threads = new ConcurrentDictionary<Guid, ProjectChatThread>(
            new Dictionary<Guid, ProjectChatThread>
            {
                [SyntheticChatFixture.OwnerPmThreadId] = SyntheticChatFixture.OwnerPmThread,
                [SyntheticChatFixture.InternalThreadId] = SyntheticChatFixture.InternalThread
            });
        _memberships = new ConcurrentDictionary<string, ChatThreadMembership>(
            SyntheticChatFixture.SeedMemberships.ToDictionary(MembershipKey));
        _messages = new ConcurrentDictionary<Guid, ProjectChatMessage>(
            SyntheticChatFixture.SeedMessages.ToDictionary(m => m.Id));
        _outbox = new ConcurrentDictionary<Guid, NotificationOutboxEntry>(
            SyntheticChatFixture.SeedOutbox.ToDictionary(e => e.Id));
    }

    public Task<IReadOnlyList<ProjectChatThread>> ListThreadsAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<IReadOnlyList<ProjectChatThread>>([]);

        IReadOnlyList<ProjectChatThread> list = _threads.Values
            .Where(t => t.ProjectId == projectId)
            .Where(t => ChatActorScopePolicy.IsRoleAllowedOnThread(actor.Role, t))
            .Where(t => _memberships.Values.Any(m =>
                m.ThreadId == t.Id && m.UserId == actor.UserId))
            .OrderBy(t => t.CreatedAt)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<ProjectChatThread?> GetThreadAsync(
        Guid projectId,
        Guid threadId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<ProjectChatThread?>(null);

        if (!_threads.TryGetValue(threadId, out var thread) || thread.ProjectId != projectId)
            return Task.FromResult<ProjectChatThread?>(null);

        if (!ChatActorScopePolicy.IsRoleAllowedOnThread(actor.Role, thread))
            return Task.FromResult<ProjectChatThread?>(null);

        return Task.FromResult<ProjectChatThread?>(thread);
    }

    public Task<IReadOnlyList<ChatThreadMembership>> ListMembershipsAsync(
        Guid threadId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<ChatThreadMembership> list = _memberships.Values
            .Where(m => m.ThreadId == threadId)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<IReadOnlyList<ProjectChatMessage>> ListMessagesAsync(
        Guid threadId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<ProjectChatMessage> list = _messages.Values
            .Where(m => m.ThreadId == threadId)
            .ToList();
        return Task.FromResult(list);
    }

    public void SaveThread(ProjectChatThread thread, ChatThreadMembership membership)
    {
        ArgumentNullException.ThrowIfNull(thread);
        ArgumentNullException.ThrowIfNull(membership);
        _threads[thread.Id] = thread;
        _memberships[MembershipKey(membership)] = membership;
    }

    public void SaveMembership(ChatThreadMembership membership)
    {
        ArgumentNullException.ThrowIfNull(membership);
        _memberships[MembershipKey(membership)] = membership;
    }

    public void SaveMessage(ProjectChatMessage message, IReadOnlyList<NotificationOutboxEntry> outbox)
    {
        ArgumentNullException.ThrowIfNull(message);
        _messages[message.Id] = message;
        foreach (var entry in outbox)
            _outbox[entry.Id] = entry;
    }

    public Task<IReadOnlyList<NotificationOutboxEntry>> ListOutboxAsync(
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<NotificationOutboxEntry> list = _outbox.Values
            .Where(e => e.ProjectId == projectId)
            .OrderBy(e => e.QueuedAt)
            .ThenBy(e => e.Id)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<NotificationOutboxEntry?> GetOutboxEntryAsync(
        Guid entryId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _outbox.TryGetValue(entryId, out var entry);
        return Task.FromResult(entry);
    }

    public void SaveOutboxEntry(NotificationOutboxEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        _outbox[entry.Id] = entry;
    }

    private static string MembershipKey(ChatThreadMembership m) =>
        $"{m.ThreadId:N}:{m.UserId:N}";
}
