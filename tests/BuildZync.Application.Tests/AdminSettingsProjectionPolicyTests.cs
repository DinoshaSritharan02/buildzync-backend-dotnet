using BuildZync.Application.Features.AdminGovernance;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.AdminGovernance;
using BuildZync.Domain.Modules.AdminGovernance;

namespace BuildZync.Application.Tests;

/// <summary>M7-06 — settings projections without privilege/commercial leakage.</summary>
public class AdminSettingsProjectionPolicyTests
{
    private readonly AdminSettingsProjectionPolicy _policy = new();
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    [Fact]
    public void Projects_Versioned_Setting_Without_Private_Fields()
    {
        var setting = new AdminOperationalSetting(
            Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"),
            "public.help",
            AdminSettingKind.PublicPolicyDocument,
            "Help text",
            RowVersion: 3,
            PolicyVersion: 2,
            IsActive: true,
            SyntheticFixtureIds.AdminUserId,
            Now,
            SyntheticFixtureIds.AdminUserId,
            Now);

        var dto = _policy.Project(ActiveProjectSyntheticFixture.PlatformAdminWithMfa(), setting);

        Assert.Equal(3, dto.RowVersion);
        Assert.Equal(2, dto.PolicyVersion);
        Assert.Empty(_policy.DetectPrivateFieldLeakage(typeof(AdminOperationalSettingDto)));
    }

    [Fact]
    public void Non_Admin_Cannot_Project_Settings()
    {
        var setting = new AdminOperationalSetting(
            Guid.NewGuid(), "k", AdminSettingKind.OperationalToggle, "v",
            1, 1, true, SyntheticFixtureIds.AdminUserId, Now,
            SyntheticFixtureIds.AdminUserId, Now);

        Assert.Throws<UnauthorizedAccessException>(() =>
            _policy.Project(ActiveProjectSyntheticFixture.ContractorPm(), setting));
    }
}
