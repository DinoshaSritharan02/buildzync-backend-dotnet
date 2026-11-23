using BuildZync.Application.Features.AdminGovernance;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.AdminGovernance;
using BuildZync.Domain.Modules.AdminGovernance;

namespace BuildZync.Application.Tests;

/// <summary>M7-05 — announcement/audit projections without commercial leakage.</summary>
public class AdminAnnouncementProjectionPolicyTests
{
    private readonly AdminAnnouncementProjectionPolicy _policy = new();
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    [Fact]
    public void Projects_Summary_And_Audit_Without_Private_Fields()
    {
        var announcement = new PlatformAnnouncement(
            Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"),
            "Platform notice",
            "Body",
            AnnouncementAudienceScope.AllEligibleUsers,
            AnnouncementStatus.DeliveryQueued,
            PayloadVersion: 1,
            IsPayloadImmutable: true,
            SyntheticFixtureIds.AdminUserId,
            Now,
            SyntheticFixtureIds.AdminUserId,
            Now,
            SyntheticFixtureIds.AdminUserId,
            Now,
            null,
            null,
            null);

        var summary = _policy.ProjectSummary(
            ActiveProjectSyntheticFixture.PlatformAdminWithMfa(),
            announcement);

        Assert.Equal(announcement.Id, summary.AnnouncementId);
        Assert.True(summary.IsPayloadImmutable);
        Assert.Empty(_policy.DetectPrivateFieldLeakage(typeof(AdminAnnouncementSummaryDto)));

        var audit = new AdminAuditEvent(
            Guid.NewGuid(),
            AdminAuditCategory.AnnouncementPublish,
            "PUBLISH",
            SyntheticFixtureIds.AdminUserId,
            announcement.Id,
            1,
            "Published",
            Now);

        var view = _policy.ProjectAuditView(
            ActiveProjectSyntheticFixture.PlatformAdminWithMfa(),
            audit);

        Assert.Equal("PUBLISH", view.Action);
        Assert.Empty(_policy.DetectPrivateFieldLeakage(typeof(AdminAnnouncementAuditViewDto)));
    }

    [Fact]
    public void Non_Admin_Projection_Is_Denied()
    {
        var announcement = new PlatformAnnouncement(
            Guid.NewGuid(), "T", "B", AnnouncementAudienceScope.OwnersOnly,
            AnnouncementStatus.Draft, 1, false, SyntheticFixtureIds.AdminUserId,
            Now, null, null, null, null, null, null, null);

        Assert.Throws<UnauthorizedAccessException>(() =>
            _policy.ProjectSummary(ActiveProjectSyntheticFixture.ContractorPm(), announcement));
    }
}
