using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Communications;

namespace BuildZync.Application.TestSupport;

/// <summary>Synthetic project chat for HTTP integration (Testing fixtures only).</summary>
public static class SyntheticChatFixture
{
    public static readonly Guid OwnerPmThreadId =
        Guid.Parse("c0111111-1111-4111-8111-111111111111");

    public static readonly Guid InternalThreadId =
        Guid.Parse("c0222222-2222-4222-8222-222222222222");

    public static readonly Guid SeedMessageId =
        Guid.Parse("c0333333-3333-4333-8333-333333333333");

    public static readonly Guid SeedOutboxEntryId =
        Guid.Parse("c0444444-4444-4444-8444-444444444444");

    public static ProjectChatThread OwnerPmThread { get; } =
        new(
            OwnerPmThreadId,
            SyntheticFixtureIds.ProjectId,
            ChatThreadKind.OwnerContractor,
            ChatThreadVisibility.OwnerAndPm,
            SyntheticFixtureIds.ContractorPmUserId,
            DateTimeOffset.Parse("2026-11-20T08:00:00Z"));

    public static ProjectChatThread InternalThread { get; } =
        new(
            InternalThreadId,
            SyntheticFixtureIds.ProjectId,
            ChatThreadKind.ContractorTeam,
            ChatThreadVisibility.InternalOnly,
            SyntheticFixtureIds.ContractorPmUserId,
            DateTimeOffset.Parse("2026-11-20T08:30:00Z"));

    public static IReadOnlyList<ChatThreadMembership> SeedMemberships { get; } =
    [
        new(OwnerPmThreadId, SyntheticFixtureIds.ProjectId, SyntheticFixtureIds.OwnerUserId,
            ActorRole.ProjectOwner, DateTimeOffset.Parse("2026-11-20T08:00:00Z")),
        new(OwnerPmThreadId, SyntheticFixtureIds.ProjectId, SyntheticFixtureIds.ContractorPmUserId,
            ActorRole.ContractorPm, DateTimeOffset.Parse("2026-11-20T08:00:00Z")),
        new(InternalThreadId, SyntheticFixtureIds.ProjectId, SyntheticFixtureIds.ContractorPmUserId,
            ActorRole.ContractorPm, DateTimeOffset.Parse("2026-11-20T08:30:00Z")),
        new(InternalThreadId, SyntheticFixtureIds.ProjectId, SyntheticFixtureIds.SupervisorUserId,
            ActorRole.SiteSupervisor, DateTimeOffset.Parse("2026-11-20T08:30:00Z"))
    ];

    public static IReadOnlyList<ProjectChatMessage> SeedMessages { get; } =
    [
        new(
            SeedMessageId,
            OwnerPmThreadId,
            SyntheticFixtureIds.ProjectId,
            SyntheticFixtureIds.ContractorPmUserId,
            "Foundation pour scheduled for Friday.",
            SourceLocale: "en",
            AiTranslationJson: null,
            AttachmentFileId: null,
            RevisesMessageId: null,
            SequenceNo: 1,
            RevisionNo: 1,
            DateTimeOffset.Parse("2026-11-20T09:00:00Z"))
    ];

    public static IReadOnlyList<NotificationOutboxEntry> SeedOutbox { get; } =
    [
        new(
            SeedOutboxEntryId,
            SyntheticFixtureIds.ProjectId,
            OwnerPmThreadId,
            SeedMessageId,
            SyntheticFixtureIds.OwnerUserId,
            NotificationChannel.InApp,
            IdempotencyKey: $"{SeedMessageId:N}:{SyntheticFixtureIds.OwnerUserId:N}:{NotificationChannel.InApp}",
            NotificationOutboxStatus.Queued,
            AttemptNo: 0,
            LastErrorCode: null,
            QueuedAt: DateTimeOffset.Parse("2026-11-20T09:00:01Z"),
            LastAttemptedAt: null,
            NextRetryAt: null)
    ];
}
