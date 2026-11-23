using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Communications;

namespace BuildZync.Domain.Tests;

/// <summary>
/// M6-16 — project chat membership, append-only messages, ordered history, outbox retries.
/// Acceptance: cross-project denial; ordered messages; duplicate outbox retries.
/// </summary>
public class ProjectChatServiceTests
{
    private static readonly Guid ProjectA = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid ProjectB = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid PmId = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid OwnerId = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid SupervisorId = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid OrgId = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    [Fact]
    public void Cross_Project_Chat_Is_Denied()
    {
        var thread = ProjectChatService.OpenThread(
            PmOn(ProjectA), ProjectA, ChatThreadKind.OwnerContractor, Now).Value!;

        var outsider = new ActorContext(PmId, ActorRole.ContractorPm, OrgId, [ProjectB], false);
        var join = ProjectChatService.JoinThread(outsider, thread, Now);

        Assert.False(join.IsSuccess);
        Assert.Equal(CommunicationsErrorCode.CrossProjectDenied, join.Error!.Code);
    }

    [Fact]
    public void Owner_Cannot_Join_Internal_Team_Thread()
    {
        var thread = ProjectChatService.OpenThread(
            PmOn(ProjectA), ProjectA, ChatThreadKind.ContractorTeam, Now).Value!;

        var join = ProjectChatService.JoinThread(OwnerOn(ProjectA), thread, Now);
        Assert.False(join.IsSuccess);
        Assert.Equal(CommunicationsErrorCode.MembershipDenied, join.Error!.Code);
    }

    [Fact]
    public void Messages_Are_Ordered_And_Revisions_Are_Append_Only()
    {
        var thread = ProjectChatService.OpenThread(
            PmOn(ProjectA), ProjectA, ChatThreadKind.OwnerContractor, Now).Value!;
        var pmMember = ProjectChatService.JoinThread(PmOn(ProjectA), thread, Now).Value!;
        var ownerMember = ProjectChatService.JoinThread(OwnerOn(ProjectA), thread, Now.AddSeconds(1)).Value!;
        var members = new[] { pmMember, ownerMember };

        var first = ProjectChatService.PostMessage(
            PmOn(ProjectA), thread, members, "Hello owner", Now.AddMinutes(1), []).Value!;
        var second = ProjectChatService.PostMessage(
            OwnerOn(ProjectA), thread, members, "Noted", Now.AddMinutes(2), [first.Message]).Value!;

        var revision = ProjectChatService.AppendRevision(
            PmOn(ProjectA), thread, members, first.Message, "Hello owner — revised",
            Now.AddMinutes(3), [first.Message, second.Message]).Value!;

        Assert.Equal(1, first.Message.SequenceNo);
        Assert.Equal(2, second.Message.SequenceNo);
        Assert.Equal(3, revision.Message.SequenceNo);
        Assert.Equal(first.Message.Id, revision.Message.RevisesMessageId);
        Assert.Equal(2, revision.Message.RevisionNo);
        Assert.Equal("Hello owner", first.Message.BodyText);

        var ordered = ProjectChatService.OrderMessages(
            [revision.Message, first.Message, second.Message]);
        Assert.Equal(new[] { 1, 2, 3 }, ordered.Select(m => m.SequenceNo).ToArray());

        var mutate = ProjectChatService.RejectMutateExistingMessage();
        Assert.False(mutate.IsSuccess);
        Assert.Equal(CommunicationsErrorCode.MessageImmutable, mutate.Error!.Code);
    }

    [Fact]
    public void Outbox_Duplicate_Enqueue_Is_Rejected_And_Retry_Is_Idempotent()
    {
        var thread = ProjectChatService.OpenThread(
            PmOn(ProjectA), ProjectA, ChatThreadKind.OwnerContractor, Now).Value!;
        var pmMember = ProjectChatService.JoinThread(PmOn(ProjectA), thread, Now).Value!;
        var ownerMember = ProjectChatService.JoinThread(OwnerOn(ProjectA), thread, Now).Value!;

        var posted = ProjectChatService.PostMessage(
            PmOn(ProjectA), thread, [pmMember, ownerMember], "Ping", Now.AddMinutes(1), []).Value!;

        Assert.Single(posted.OutboxEntries);
        var entry = posted.OutboxEntries[0];
        Assert.Equal(OwnerId, entry.RecipientUserId);
        Assert.Equal(NotificationOutboxStatus.Queued, entry.Status);

        var dup = NotificationOutboxService.Enqueue(
            ProjectA, thread.Id, posted.Message.Id, OwnerId, NotificationChannel.InApp,
            Now.AddMinutes(2), posted.OutboxEntries);
        Assert.False(dup.IsSuccess);
        Assert.Equal(CommunicationsErrorCode.DuplicateOutbox, dup.Error!.Code);

        var delivered = NotificationOutboxService.RetryOrAcknowledge(
            entry, deliverySucceeded: true, Now.AddMinutes(3)).Value!;
        Assert.Equal(NotificationOutboxStatus.Delivered, delivered.Status);
        Assert.Equal(1, delivered.AttemptNo);

        var duplicateRetry = NotificationOutboxService.RetryOrAcknowledge(
            delivered, deliverySucceeded: true, Now.AddMinutes(4)).Value!;
        Assert.Same(delivered, duplicateRetry); // record equality via with-no-change; same values
        Assert.Equal(1, duplicateRetry.AttemptNo);
        Assert.Equal(NotificationOutboxStatus.Delivered, duplicateRetry.Status);
    }

    [Fact]
    public void Failed_Outbox_Retry_Increments_Attempt()
    {
        var entry = new NotificationOutboxEntry(
            Guid.NewGuid(), ProjectA, Guid.NewGuid(), Guid.NewGuid(), OwnerId,
            NotificationChannel.Push, "key-1", NotificationOutboxStatus.Queued,
            0, null, Now, null, null);

        var failed = NotificationOutboxService.RetryOrAcknowledge(
            entry, deliverySucceeded: false, Now.AddMinutes(1), "TIMEOUT").Value!;

        Assert.Equal(NotificationOutboxStatus.Retrying, failed.Status);
        Assert.Equal(1, failed.AttemptNo);
        Assert.Equal("TIMEOUT", failed.LastErrorCode);
        Assert.NotNull(failed.NextRetryAt);
    }

    [Fact]
    public void Supervisor_Can_Join_Internal_Team_Thread()
    {
        var thread = ProjectChatService.OpenThread(
            PmOn(ProjectA), ProjectA, ChatThreadKind.ContractorTeam, Now).Value!;
        var supervisor = new ActorContext(SupervisorId, ActorRole.SiteSupervisor, OrgId, [ProjectA], false);

        var join = ProjectChatService.JoinThread(supervisor, thread, Now);
        Assert.True(join.IsSuccess);
    }

    private static ActorContext PmOn(Guid projectId) =>
        new(PmId, ActorRole.ContractorPm, OrgId, [projectId], false);

    private static ActorContext OwnerOn(Guid projectId) =>
        new(OwnerId, ActorRole.ProjectOwner, null, [projectId], false);
}
