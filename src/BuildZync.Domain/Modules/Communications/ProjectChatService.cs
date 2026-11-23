using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.Communications;

/// <summary>
/// M6-16 project chat: authorised membership, append-only messages/revisions/translations,
/// and notification outbox fan-out.
/// </summary>
public static class ProjectChatService
{
    public static CommunicationsResult<ProjectChatThread> OpenThread(
        ActorContext actor,
        Guid projectId,
        ChatThreadKind kind,
        DateTimeOffset createdAt,
        Guid? threadId = null)
    {
        var scope = ChatActorScopePolicy.EnsureAssignedToProject(actor, projectId);
        if (!scope.IsSuccess)
            return FailThread(scope.Error!);

        var visibility = kind == ChatThreadKind.OwnerContractor
            ? ChatThreadVisibility.OwnerAndPm
            : ChatThreadVisibility.InternalOnly;

        if (!ChatActorScopePolicy.IsRoleAllowedOnThread(actor.Role, new ProjectChatThread(
                Guid.Empty, projectId, kind, visibility, actor.UserId, createdAt)))
        {
            return CommunicationsResult<ProjectChatThread>.Fail(
                CommunicationsErrorCode.MembershipDenied,
                $"Role {actor.Role} cannot open {kind} threads.");
        }

        return CommunicationsResult<ProjectChatThread>.Ok(
            new ProjectChatThread(
                threadId ?? Guid.NewGuid(),
                projectId,
                kind,
                visibility,
                actor.UserId,
                createdAt));
    }

    public static CommunicationsResult<ChatThreadMembership> JoinThread(
        ActorContext actor,
        ProjectChatThread thread,
        DateTimeOffset joinedAt)
    {
        var scope = ChatActorScopePolicy.EnsureAssignedToProject(actor, thread.ProjectId);
        if (!scope.IsSuccess)
            return FailMembership(scope.Error!);

        if (!ChatActorScopePolicy.IsRoleAllowedOnThread(actor.Role, thread))
        {
            return CommunicationsResult<ChatThreadMembership>.Fail(
                CommunicationsErrorCode.MembershipDenied,
                $"Role {actor.Role} cannot join {thread.Visibility} thread '{thread.Id}'.");
        }

        return CommunicationsResult<ChatThreadMembership>.Ok(
            new ChatThreadMembership(thread.Id, thread.ProjectId, actor.UserId, actor.Role, joinedAt));
    }

    public static CommunicationsResult<ChatPostResult> PostMessage(
        ActorContext actor,
        ProjectChatThread thread,
        IReadOnlyList<ChatThreadMembership> memberships,
        string bodyText,
        DateTimeOffset sentAt,
        IReadOnlyList<ProjectChatMessage> existingMessages,
        string? sourceLocale = null,
        string? aiTranslationJson = null,
        Guid? attachmentFileId = null,
        Guid? messageId = null)
    {
        var gate = EnsureCanPost(actor, thread, memberships);
        if (!gate.IsSuccess)
            return FailPost(gate.Error!);

        if (string.IsNullOrWhiteSpace(bodyText))
        {
            return CommunicationsResult<ChatPostResult>.Fail(
                CommunicationsErrorCode.ValidationFailed,
                "body_text is required.");
        }

        var sequence = NextSequence(existingMessages, thread.Id);
        var message = new ProjectChatMessage(
            messageId ?? Guid.NewGuid(),
            thread.Id,
            thread.ProjectId,
            actor.UserId,
            bodyText.Trim(),
            sourceLocale,
            aiTranslationJson,
            attachmentFileId,
            RevisesMessageId: null,
            sequence,
            RevisionNo: 1,
            sentAt);

        var outbox = BuildOutbox(thread, message, memberships, actor.UserId, sentAt);
        return CommunicationsResult<ChatPostResult>.Ok(new ChatPostResult(message, outbox));
    }

    /// <summary>
    /// Append-only revision — prior message body remains immutable.
    /// </summary>
    public static CommunicationsResult<ChatPostResult> AppendRevision(
        ActorContext actor,
        ProjectChatThread thread,
        IReadOnlyList<ChatThreadMembership> memberships,
        ProjectChatMessage original,
        string revisedBodyText,
        DateTimeOffset sentAt,
        IReadOnlyList<ProjectChatMessage> existingMessages,
        string? sourceLocale = null,
        string? aiTranslationJson = null,
        Guid? messageId = null)
    {
        var gate = EnsureCanPost(actor, thread, memberships);
        if (!gate.IsSuccess)
            return FailPost(gate.Error!);

        if (original.ThreadId != thread.Id || original.ProjectId != thread.ProjectId)
        {
            return CommunicationsResult<ChatPostResult>.Fail(
                CommunicationsErrorCode.CrossProjectDenied,
                "Cannot revise a message from another thread/project.");
        }

        if (original.SenderUserId != actor.UserId)
        {
            return CommunicationsResult<ChatPostResult>.Fail(
                CommunicationsErrorCode.MembershipDenied,
                "Only the original sender may append a revision.");
        }

        if (string.IsNullOrWhiteSpace(revisedBodyText))
        {
            return CommunicationsResult<ChatPostResult>.Fail(
                CommunicationsErrorCode.ValidationFailed,
                "revised body_text is required.");
        }

        var sequence = NextSequence(existingMessages, thread.Id);
        var revision = new ProjectChatMessage(
            messageId ?? Guid.NewGuid(),
            thread.Id,
            thread.ProjectId,
            actor.UserId,
            revisedBodyText.Trim(),
            sourceLocale ?? original.SourceLocale,
            aiTranslationJson,
            original.AttachmentFileId,
            RevisesMessageId: original.Id,
            sequence,
            RevisionNo: original.RevisionNo + 1,
            sentAt);

        var outbox = BuildOutbox(thread, revision, memberships, actor.UserId, sentAt);
        return CommunicationsResult<ChatPostResult>.Ok(new ChatPostResult(revision, outbox));
    }

    public static CommunicationsResult<object> RejectMutateExistingMessage() =>
        CommunicationsResult<object>.Fail(
            CommunicationsErrorCode.MessageImmutable,
            "Chat messages are append-only; mutate prior rows is forbidden — use AppendRevision.");

    public static IReadOnlyList<ProjectChatMessage> OrderMessages(
        IEnumerable<ProjectChatMessage> messages) =>
        messages
            .OrderBy(m => m.SequenceNo)
            .ThenBy(m => m.SentAt)
            .ThenBy(m => m.Id)
            .ToList();

    private static CommunicationsResult<ActorContext> EnsureCanPost(
        ActorContext actor,
        ProjectChatThread thread,
        IReadOnlyList<ChatThreadMembership> memberships)
    {
        var scope = ChatActorScopePolicy.EnsureAssignedToProject(actor, thread.ProjectId);
        if (!scope.IsSuccess)
            return scope;

        if (!ChatActorScopePolicy.IsRoleAllowedOnThread(actor.Role, thread))
        {
            return CommunicationsResult<ActorContext>.Fail(
                CommunicationsErrorCode.MembershipDenied,
                $"Role {actor.Role} cannot post on {thread.Visibility} threads.");
        }

        if (!memberships.Any(m =>
                m.ThreadId == thread.Id &&
                m.ProjectId == thread.ProjectId &&
                m.UserId == actor.UserId))
        {
            return CommunicationsResult<ActorContext>.Fail(
                CommunicationsErrorCode.MembershipDenied,
                $"Actor '{actor.UserId}' is not a member of thread '{thread.Id}'.");
        }

        return CommunicationsResult<ActorContext>.Ok(actor);
    }

    private static int NextSequence(IReadOnlyList<ProjectChatMessage> existing, Guid threadId) =>
        existing.Where(m => m.ThreadId == threadId).Select(m => m.SequenceNo).DefaultIfEmpty(0).Max() + 1;

    private static IReadOnlyList<NotificationOutboxEntry> BuildOutbox(
        ProjectChatThread thread,
        ProjectChatMessage message,
        IReadOnlyList<ChatThreadMembership> memberships,
        Guid senderUserId,
        DateTimeOffset queuedAt) =>
        memberships
            .Where(m => m.ThreadId == thread.Id && m.UserId != senderUserId)
            .Select(m => new NotificationOutboxEntry(
                Guid.NewGuid(),
                thread.ProjectId,
                thread.Id,
                message.Id,
                m.UserId,
                NotificationChannel.InApp,
                IdempotencyKey: $"{message.Id:N}:{m.UserId:N}:InApp",
                NotificationOutboxStatus.Queued,
                AttemptNo: 0,
                LastErrorCode: null,
                queuedAt,
                LastAttemptedAt: null,
                NextRetryAt: null))
            .ToList();

    private static CommunicationsResult<ProjectChatThread> FailThread(CommunicationsError error) =>
        CommunicationsResult<ProjectChatThread>.Fail(error.Code, error.Message);

    private static CommunicationsResult<ChatThreadMembership> FailMembership(CommunicationsError error) =>
        CommunicationsResult<ChatThreadMembership>.Fail(error.Code, error.Message);

    private static CommunicationsResult<ChatPostResult> FailPost(CommunicationsError error) =>
        CommunicationsResult<ChatPostResult>.Fail(error.Code, error.Message);
}
