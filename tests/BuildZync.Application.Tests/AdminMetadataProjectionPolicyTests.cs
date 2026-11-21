using BuildZync.Application.Features.AdminGovernance;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.AdminGovernance;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.AdminGovernance;

namespace BuildZync.Application.Tests;

/// <summary>
/// M7-04 — Admin registry/dashboard metadata-only projections.
/// Private quotes, wage, Vault, chat and financial detail excluded.
/// </summary>
public class AdminMetadataProjectionPolicyTests
{
    private readonly AdminMetadataProjectionPolicy _policy = new();
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    [Fact]
    public void Admin_With_Mfa_Can_Receive_Metadata_Only_Dashboard()
    {
        var dto = _policy.CreateSafeDashboard(
            ActiveProjectSyntheticFixture.PlatformAdminWithMfa(),
            totalNonAdminUsers: 120,
            projectPortfolioCount: 45,
            pendingVerificationCases: 7,
            reportingPeriod: "30d");

        Assert.Equal(120, dto.TotalNonAdminUsers);
        Assert.Equal(45, dto.ProjectPortfolioCount);
        Assert.Equal(7, dto.PendingVerificationCases);
        Assert.Empty(_policy.DetectPrivateFieldLeakage(typeof(AdminDashboardMetadataDto)));
    }

    [Fact]
    public void ProjectDashboard_Maps_Snapshot_Without_Commercial_Fields()
    {
        var snapshot = new AdminDashboardSnapshot(
            10,
            3,
            1,
            "7d",
            new Dictionary<string, int> { [nameof(ProjectLifecycleStatus.Active)] = 3 });

        var dto = _policy.ProjectDashboard(
            ActiveProjectSyntheticFixture.PlatformAdminWithMfa(),
            snapshot);

        Assert.Equal(10, dto.TotalNonAdminUsers);
        Assert.Equal(3, dto.ProjectPortfolioCount);
        Assert.Equal(1, dto.PendingVerificationCases);
        Assert.Equal("7d", dto.ReportingPeriod);
    }

    [Fact]
    public void Admin_Without_Mfa_Is_Denied()
    {
        Assert.Throws<UnauthorizedAccessException>(() =>
            _policy.CreateSafeDashboard(
                ActiveProjectSyntheticFixture.PlatformAdminWithoutMfa(),
                1,
                1,
                1,
                "30d"));
    }

    [Fact]
    public void ContractorPm_Cannot_Access_Governance_Projection()
    {
        Assert.Throws<UnauthorizedAccessException>(() =>
            _policy.CreateSafeRegistryItem(
                ActiveProjectSyntheticFixture.ContractorPm(),
                SyntheticFixtureIds.ProjectId,
                "Active",
                "Colombo",
                DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Registry_Page_Projects_Metadata_Only_Items()
    {
        var search = AdminProjectRegistryService.Search(
            ActiveProjectSyntheticFixture.PlatformAdminWithMfa(),
            [
                new AdminProjectRegistryRecord(
                    SyntheticFixtureIds.ProjectId,
                    ProjectLifecycleStatus.Active,
                    "Colombo",
                    Now),
                new AdminProjectRegistryRecord(
                    Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb"),
                    ProjectLifecycleStatus.Handover,
                    "Galle",
                    Now.AddHours(-1))
            ],
            new AdminProjectRegistryQuery(PageSize: 10)).Value!;

        var page = _policy.ProjectRegistryPage(
            ActiveProjectSyntheticFixture.PlatformAdminWithMfa(),
            search);

        Assert.Equal(2, page.TotalCount);
        Assert.Equal(2, page.Items.Count);
        Assert.Equal("Colombo", page.Items[0].District);
        Assert.Equal(nameof(ProjectLifecycleStatus.Active), page.Items[0].LifecycleStatus);
        Assert.Empty(_policy.DetectPrivateFieldLeakage(typeof(AdminProjectRegistryItemDto)));
        Assert.Empty(_policy.DetectPrivateFieldLeakage(typeof(AdminProjectRegistryPageDto)));
    }

    [Theory]
    [InlineData("contractSum")]
    [InlineData("wage")]
    [InlineData("quote")]
    [InlineData("privateQuote")]
    [InlineData("companyAiVault")]
    [InlineData("vault")]
    [InlineData("bankSlip")]
    [InlineData("ownerEmail")]
    [InlineData("fullSiteAddress")]
    [InlineData("privateChat")]
    [InlineData("chat")]
    [InlineData("financialDetail")]
    public void Forbidden_Commercial_Fields_Are_Blocked(string fieldName)
    {
        Assert.True(_policy.IsForbiddenCommercialField(fieldName));
    }

    [Fact]
    public void Metadata_Fields_Are_Not_Forbidden()
    {
        Assert.False(_policy.IsForbiddenCommercialField("district"));
        Assert.False(_policy.IsForbiddenCommercialField("lifecycleStatus"));
        Assert.False(_policy.IsForbiddenCommercialField("projectId"));
        Assert.False(_policy.IsForbiddenCommercialField("createdAtUtc"));
    }
}
