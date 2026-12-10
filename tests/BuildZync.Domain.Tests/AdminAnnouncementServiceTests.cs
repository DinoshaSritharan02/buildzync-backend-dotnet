using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.AdminGovernance;

namespace BuildZync.Domain.Tests;

/// <summary>
/// M7-05 — announcement publish/moderate + delivery retries.
/// Acceptance: approved actor/scope, delivery retries, history preservation.
/// </summary>
public class AdminAnnouncementServiceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    [Fact]
    public void Publish_Freezes_Payload_And_Queues_Idempotent_Delivery()
    {
        var draft = AdminAnnouncementService.CreateDraft(
            Admin(), "Maintenance window", "Platform offline 02:00–03:00",
            AnnouncementAudienceScope.AllEligibleUsers, Now).Value!;

        var validated = AdminAnnouncementService.Validate(Admin(), draft, Now.AddMinutes(1)).Value!.Announcement;
        var published = AdminAnnouncementService.Publish(
            Admin(), validated, Now.AddMinutes(2), existingAttempts: []).Value!;

        Assert.True(published.Announcement.IsPayloadImmutable);
        Assert.Equal(AnnouncementStatus.DeliveryQueued, published.Announcement.Status);
        Assert.Equal(2, published.DeliveryAttempts.Count);
        Assert.Equal("PUBLISH", published.AuditEvent.Action);
        Assert.Equal(validated.PayloadVersion, published.DeliveryAttempts[0].PayloadVersion);

        var mutate = AdminAnnouncementService.ConfigureDraft(
            Admin(), published.Announcement, "Hacked", null, null, Now.AddMinutes(3));
        Assert.False(mutate.IsSuccess);
        Assert.Equal(AdminGovernanceErrorCode.PayloadImmutable, mutate.Error!.Code);
    }

    [Fact]
    public void Configure_Draft_Bumps_Payload_Version_And_Resets_Validation()
    {
        var draft = AdminAnnouncementService.CreateDraft(
            Admin(), "Title", "Body", AnnouncementAudienceScope.OwnersOnly, Now).Value!;
        var validated = AdminAnnouncementService.Validate(Admin(), draft, Now.AddMinutes(1)).Value!.Announcement;

        var configured = AdminAnnouncementService.ConfigureDraft(
            Admin(), validated, "Title v2", "Body v2", AnnouncementAudienceScope.ContractorsOnly,
            Now.AddMinutes(2)).Value!;

        Assert.Equal(2, configured.Announcement.PayloadVersion);
        Assert.Equal(AnnouncementStatus.Draft, configured.Announcement.Status);
        Assert.Null(configured.Announcement.ValidatedAt);
        Assert.Equal(AdminAuditCategory.AnnouncementConfigure, configured.Audit.Category);
    }

    [Fact]
    public void Delivery_Retry_Is_Idempotent_After_Success_No_Double_Broadcast()
    {
        var published = PublishSample();
        var attempt = published.DeliveryAttempts[0];

        var first = AdminAnnouncementService.RetryDelivery(
            Admin(), published.Announcement, attempt, deliverySucceeded: true, Now.AddMinutes(5)).Value!;

        Assert.False(first.WasAlreadyTerminal);
        Assert.Equal(AnnouncementDeliveryStatus.Delivered, first.Attempt.Status);
        Assert.Equal(1, first.Attempt.AttemptNo);
        Assert.NotNull(first.AuditEvent);

        var second = AdminAnnouncementService.RetryDelivery(
            Admin(), first.Announcement, first.Attempt, deliverySucceeded: true, Now.AddMinutes(6)).Value!;

        Assert.True(second.WasAlreadyTerminal);
        Assert.Equal(1, second.Attempt.AttemptNo);
        Assert.Null(second.AuditEvent);
        Assert.Equal(first.Attempt.IdempotencyKey, second.Attempt.IdempotencyKey);
    }

    [Fact]
    public void Failed_Delivery_Retry_Schedules_Next_Attempt()
    {
        var published = PublishSample();
        var attempt = published.DeliveryAttempts[1];

        var retry = AdminAnnouncementService.RetryDelivery(
            Admin(),
            published.Announcement,
            attempt,
            deliverySucceeded: false,
            Now.AddMinutes(5),
            errorCode: "SMTP_TIMEOUT",
            retryDelay: TimeSpan.FromMinutes(2)).Value!;

        Assert.Equal(AnnouncementDeliveryStatus.Retrying, retry.Attempt.Status);
        Assert.Equal("SMTP_TIMEOUT", retry.Attempt.LastErrorCode);
        Assert.Equal(Now.AddMinutes(7), retry.Attempt.NextRetryAt);
        Assert.Equal(AnnouncementStatus.PartialFailure, retry.Announcement.Status);
    }

    [Fact]
    public void Moderate_Withdraw_Preserves_Payload_And_Requires_Reason()
    {
        var published = PublishSample();

        var missing = AdminAnnouncementService.ModerateWithdraw(
            Admin(), published.Announcement, "  ", Now.AddMinutes(10));
        Assert.False(missing.IsSuccess);
        Assert.Equal(AdminGovernanceErrorCode.ModerationReasonRequired, missing.Error!.Code);

        var withdrawn = AdminAnnouncementService.ModerateWithdraw(
            Admin(), published.Announcement, "Incorrect audience", Now.AddMinutes(10)).Value!;

        Assert.Equal(AnnouncementStatus.Withdrawn, withdrawn.Announcement.Status);
        Assert.True(withdrawn.Announcement.IsPayloadImmutable);
        Assert.Equal(published.Announcement.Title, withdrawn.Announcement.Title);
        Assert.Equal(published.Announcement.PayloadVersion, withdrawn.Announcement.PayloadVersion);
        Assert.Equal("WITHDRAW", withdrawn.AuditEvent.Action);

        var retry = AdminAnnouncementService.RetryDelivery(
            Admin(),
            withdrawn.Announcement,
            published.DeliveryAttempts[0],
            deliverySucceeded: true,
            Now.AddMinutes(11));
        Assert.False(retry.IsSuccess);
        Assert.Equal(AdminGovernanceErrorCode.InvalidState, retry.Error!.Code);
    }

    [Fact]
    public void Non_Admin_And_Admin_Without_Mfa_Are_Denied()
    {
        var pm = AdminAnnouncementService.CreateDraft(
            Pm(), "T", "B", AnnouncementAudienceScope.OwnersOnly, Now);
        Assert.Equal(AdminGovernanceErrorCode.ActorNotInScope, pm.Error!.Code);

        var noMfa = AdminAnnouncementService.CreateDraft(
            Admin() with { MfaVerified = false }, "T", "B",
            AnnouncementAudienceScope.OwnersOnly, Now);
        Assert.Equal(AdminGovernanceErrorCode.MfaRequired, noMfa.Error!.Code);
    }

    [Fact]
    public void Duplicate_Publish_Delivery_Keys_Are_Rejected()
    {
        var published = PublishSample();
        var again = AdminAnnouncementService.Publish(
            Admin(),
            published.Announcement with { Status = AnnouncementStatus.Validated, IsPayloadImmutable = false },
            Now.AddMinutes(3),
            published.DeliveryAttempts);

        Assert.False(again.IsSuccess);
        Assert.Equal(AdminGovernanceErrorCode.DuplicateDelivery, again.Error!.Code);
    }

    [Fact]
    public void MarkDeliveryAggregate_Resolves_Delivered_Vs_PartialFailure()
    {
        var published = PublishSample();
        var a0 = published.DeliveryAttempts[0] with
        {
            Status = AnnouncementDeliveryStatus.Delivered,
            AttemptNo = 1
        };
        var a1 = published.DeliveryAttempts[1] with
        {
            Status = AnnouncementDeliveryStatus.Retrying,
            AttemptNo = 1
        };

        var partial = AdminAnnouncementService.MarkDeliveryAggregate(
            Admin(), published.Announcement, [a0, a1]).Value!;
        Assert.Equal(AnnouncementStatus.PartialFailure, partial.Status);

        var a1Ok = a1 with { Status = AnnouncementDeliveryStatus.Delivered };
        var all = AdminAnnouncementService.MarkDeliveryAggregate(
            Admin(), published.Announcement, [a0, a1Ok]).Value!;
        Assert.Equal(AnnouncementStatus.Delivered, all.Status);
    }

    private static AnnouncementPublishResult PublishSample()
    {
        var draft = AdminAnnouncementService.CreateDraft(
            Admin(), "Notice", "Body text", AnnouncementAudienceScope.ContractorsOnly, Now).Value!;
        var validated = AdminAnnouncementService.Validate(Admin(), draft, Now.AddMinutes(1)).Value!.Announcement;
        return AdminAnnouncementService.Publish(
            Admin(), validated, Now.AddMinutes(2), existingAttempts: []).Value!;
    }

    private static ActorContext Admin() =>
        new(
            Guid.Parse("99999999-9999-4999-8999-999999999999"),
            ActorRole.PlatformAdmin,
            null,
            [],
            MfaVerified: true);

    private static ActorContext Pm() =>
        new(
            Guid.Parse("44444444-4444-4444-8444-444444444444"),
            ActorRole.ContractorPm,
            Guid.Parse("22222222-2222-4222-8222-222222222222"),
            [Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa")],
            MfaVerified: false);
}
