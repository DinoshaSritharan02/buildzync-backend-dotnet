using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.AdminGovernance;

namespace BuildZync.Domain.Tests;

/// <summary>
/// M7-04 — Admin project registry search/pagination + dashboard metadata.
/// Acceptance: private quotes, wage, Vault, chat and financial detail excluded.
/// </summary>
public class AdminProjectRegistryServiceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    private static readonly Guid ProjectA = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
    private static readonly Guid ProjectB = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb");
    private static readonly Guid ProjectC = Guid.Parse("cccccccc-cccc-4ccc-8ccc-cccccccccccc");
    private static readonly Guid ProjectD = Guid.Parse("dddddddd-dddd-4ddd-8ddd-dddddddddddd");
    private static readonly Guid ProjectE = Guid.Parse("eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee");

    [Fact]
    public void Search_Returns_Bounded_Page_Ordered_By_CreatedAt_Desc()
    {
        var page = AdminProjectRegistryService.Search(
            Admin(),
            SamplePortfolio(),
            new AdminProjectRegistryQuery(Page: 1, PageSize: 2)).Value!;

        Assert.Equal(2, page.Items.Count);
        Assert.Equal(5, page.TotalCount);
        Assert.True(page.HasMore);
        Assert.Equal(ProjectE, page.Items[0].ProjectId);
        Assert.Equal(ProjectD, page.Items[1].ProjectId);
    }

    [Fact]
    public void Search_Filters_By_District_And_Lifecycle()
    {
        var page = AdminProjectRegistryService.Search(
            Admin(),
            SamplePortfolio(),
            new AdminProjectRegistryQuery(
                District: "Colombo",
                LifecycleStatus: ProjectLifecycleStatus.Active,
                Page: 1,
                PageSize: 20)).Value!;

        Assert.Equal(2, page.TotalCount);
        Assert.All(page.Items, i =>
        {
            Assert.Equal("Colombo", i.District);
            Assert.Equal(ProjectLifecycleStatus.Active, i.LifecycleStatus);
        });
        Assert.False(page.HasMore);
    }

    [Fact]
    public void Search_Text_Matches_District_Lifecycle_Or_ProjectId()
    {
        var byDistrict = AdminProjectRegistryService.Search(
            Admin(),
            SamplePortfolio(),
            new AdminProjectRegistryQuery(SearchText: "galle")).Value!;
        Assert.Single(byDistrict.Items);
        Assert.Equal(ProjectC, byDistrict.Items[0].ProjectId);

        var byLifecycle = AdminProjectRegistryService.Search(
            Admin(),
            SamplePortfolio(),
            new AdminProjectRegistryQuery(SearchText: "Handover")).Value!;
        Assert.Single(byLifecycle.Items);
        Assert.Equal(ProjectD, byLifecycle.Items[0].ProjectId);

        var byId = AdminProjectRegistryService.Search(
            Admin(),
            SamplePortfolio(),
            new AdminProjectRegistryQuery(SearchText: "cccccccc")).Value!;
        Assert.Single(byId.Items);
        Assert.Equal(ProjectC, byId.Items[0].ProjectId);
    }

    [Fact]
    public void Search_Rejects_PageSize_Above_Max()
    {
        var result = AdminProjectRegistryService.Search(
            Admin(),
            SamplePortfolio(),
            new AdminProjectRegistryQuery(PageSize: AdminProjectRegistryService.MaxPageSize + 1));

        Assert.False(result.IsSuccess);
        Assert.Equal(AdminGovernanceErrorCode.PageSizeExceeded, result.Error!.Code);
    }

    [Fact]
    public void Non_Admin_And_Admin_Without_Mfa_Are_Denied()
    {
        var pm = AdminProjectRegistryService.Search(
            Pm(),
            SamplePortfolio(),
            new AdminProjectRegistryQuery());
        Assert.False(pm.IsSuccess);
        Assert.Equal(AdminGovernanceErrorCode.ActorNotInScope, pm.Error!.Code);

        var noMfa = AdminProjectRegistryService.Search(
            Admin() with { MfaVerified = false },
            SamplePortfolio(),
            new AdminProjectRegistryQuery());
        Assert.False(noMfa.IsSuccess);
        Assert.Equal(AdminGovernanceErrorCode.MfaRequired, noMfa.Error!.Code);
    }

    [Fact]
    public void Dashboard_Aggregates_Metadata_Only_Portfolio_Counts()
    {
        var snapshot = AdminProjectRegistryService.BuildDashboard(
            Admin(),
            SamplePortfolio(),
            totalNonAdminUsers: 120,
            pendingVerificationCases: 7,
            reportingPeriod: "30d").Value!;

        Assert.Equal(120, snapshot.TotalNonAdminUsers);
        Assert.Equal(5, snapshot.ProjectPortfolioCount);
        Assert.Equal(7, snapshot.PendingVerificationCases);
        Assert.Equal("30d", snapshot.ReportingPeriod);
        Assert.Equal(2, snapshot.LifecycleCounts[nameof(ProjectLifecycleStatus.Active)]);
        Assert.Equal(1, snapshot.LifecycleCounts[nameof(ProjectLifecycleStatus.Handover)]);
        Assert.Equal(1, snapshot.LifecycleCounts[nameof(ProjectLifecycleStatus.Completed)]);
        Assert.Equal(1, snapshot.LifecycleCounts[nameof(ProjectLifecycleStatus.Tendering)]);
    }

    [Theory]
    [InlineData("quote")]
    [InlineData("wage")]
    [InlineData("vault")]
    [InlineData("privateChat")]
    [InlineData("financialDetail")]
    [InlineData("companyAiVault")]
    public void Commercial_Fields_Are_Denied_For_Registry_Enrichment(string field)
    {
        Assert.True(AdminProjectRegistryService.IsDeniedCommercialQueryField(field));

        var denied = AdminProjectRegistryService.DenyCommercialField(field);
        Assert.False(denied.IsSuccess);
        Assert.Equal(AdminGovernanceErrorCode.CommercialFieldDenied, denied.Error!.Code);
    }

    [Fact]
    public void Registry_Records_Carry_Only_Metadata_Shape()
    {
        var record = SamplePortfolio()[0];
        var props = typeof(AdminProjectRegistryRecord).GetProperties()
            .Select(p => p.Name)
            .OrderBy(n => n)
            .ToArray();

        Assert.Equal(
            ["CreatedAtUtc", "District", "LifecycleStatus", "ProjectId"],
            props);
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
            [ProjectA],
            MfaVerified: false);

    private static IReadOnlyList<AdminProjectRegistryRecord> SamplePortfolio() =>
    [
        new(ProjectA, ProjectLifecycleStatus.Active, "Colombo", Now.AddDays(-5)),
        new(ProjectB, ProjectLifecycleStatus.Active, "Colombo", Now.AddDays(-4)),
        new(ProjectC, ProjectLifecycleStatus.Tendering, "Galle", Now.AddDays(-3)),
        new(ProjectD, ProjectLifecycleStatus.Handover, "Kandy", Now.AddDays(-2)),
        new(ProjectE, ProjectLifecycleStatus.Completed, "Colombo", Now.AddDays(-1))
    ];
}
