using BuildZync.Application.Features.PlanningQuality;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Domain.Common;

namespace BuildZync.Application.Tests;

/// <summary>M4-04 — PM / Supervisor / Owner / Admin planning projections + private field leakage.</summary>
public class RoleScopedPlanningProjectionPolicyTests
{
    private readonly RoleScopedPlanningProjectionPolicy _policy = new();

    private static TaskPlanningSource Source(bool published = true) =>
        new(
            TaskId: Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"),
            ProjectId: SyntheticFixtureIds.ProjectId,
            MilestoneId: SyntheticFixtureIds.FoundationMilestoneId,
            TaskCode: "TSK-01",
            Title: "Excavate footing",
            Status: "InProgress",
            CompletionPct: 40,
            PublishedToOwner: published,
            AssignedToUserId: SyntheticFixtureIds.SupervisorUserId,
            InternalLabourRateMinorUnits: 250_000,
            InternalCostMinorUnits: 1_500_000,
            WageTotalMinorUnits: 900_000,
            MarginMinorUnits: 300_000);

    [Fact]
    public void Pm_Projection_Includes_Private_Cost_Fields()
    {
        var dto = _policy.ProjectForPm(ActiveProjectSyntheticFixture.ContractorPm(), Source());

        Assert.Equal(250_000, dto.InternalLabourRateMinorUnits);
        Assert.Equal(1_500_000, dto.InternalCostMinorUnits);
        Assert.Equal(900_000, dto.WageTotalMinorUnits);
    }

    [Fact]
    public void Supervisor_Projection_Omits_Wages_Rates_And_Costs()
    {
        var dto = _policy.ProjectForSupervisor(
            ActiveProjectSyntheticFixture.AssignedSupervisor(),
            Source());

        Assert.Equal("TSK-01", dto.TaskCode);
        Assert.Equal(40, dto.CompletionPct);

        var leaks = _policy.DetectPrivateFieldLeakage(typeof(SupervisorTaskPlanningDto));
        Assert.Empty(leaks);
    }

    [Fact]
    public void Owner_Projection_Is_Published_Only_Without_Private_Fields()
    {
        var published = _policy.ProjectForOwner(ActiveProjectSyntheticFixture.Owner(), Source(published: true));
        Assert.NotNull(published);
        Assert.Equal(40, published!.PublishedCompletionPct);

        var unpublished = _policy.ProjectForOwner(ActiveProjectSyntheticFixture.Owner(), Source(published: false));
        Assert.Null(unpublished);

        var leaks = _policy.DetectPrivateFieldLeakage(typeof(OwnerTaskPlanningDto));
        Assert.Empty(leaks);
    }

    [Fact]
    public void Admin_Projection_Is_Metadata_Only_Without_Commercial_Amounts()
    {
        var dto = _policy.ProjectForAdmin(
            ActiveProjectSyntheticFixture.PlatformAdminWithMfa(),
            SyntheticFixtureIds.ProjectId,
            nameof(ProjectLifecycleStatus.Active),
            [Source(published: true), Source(published: false) with { TaskId = Guid.NewGuid() }]);

        Assert.Equal(2, dto.TaskCount);
        Assert.Equal(1, dto.PublishedTaskCount);

        var leaks = _policy.DetectPrivateFieldLeakage(typeof(AdminTaskPlanningMetadataDto));
        Assert.Empty(leaks);
    }

    [Fact]
    public void Admin_Without_Mfa_Cannot_Receive_Planning_Metadata()
    {
        Assert.Throws<UnauthorizedAccessException>(() =>
            _policy.ProjectForAdmin(
                ActiveProjectSyntheticFixture.PlatformAdminWithoutMfa(),
                SyntheticFixtureIds.ProjectId,
                "Active",
                [Source()]));
    }

    [Fact]
    public void Unassigned_Supervisor_Cannot_Receive_Projection()
    {
        Assert.Throws<UnauthorizedAccessException>(() =>
            _policy.ProjectForSupervisor(
                ActiveProjectSyntheticFixture.UnassignedSupervisor(),
                Source()));
    }

    [Fact]
    public void Wrong_Role_Cannot_Use_Owner_Projection()
    {
        Assert.Throws<UnauthorizedAccessException>(() =>
            _policy.ProjectForOwner(
                ActiveProjectSyntheticFixture.ContractorPm(),
                Source()));
    }

    [Theory]
    [InlineData("wage")]
    [InlineData("WageTotalMinorUnits")]
    [InlineData("InternalLabourRateMinorUnits")]
    [InlineData("InternalCostMinorUnits")]
    [InlineData("MarginMinorUnits")]
    [InlineData("rates")]
    public void Private_Commercial_Fields_Are_Flagged(string fieldName)
    {
        Assert.True(_policy.IsPrivateCommercialField(fieldName));
    }

    [Fact]
    public void Pm_Dto_Is_Allowed_To_Carry_Private_Fields_By_Design()
    {
        var leaks = _policy.DetectPrivateFieldLeakage(typeof(PmTaskPlanningDto));
        Assert.Contains(leaks, name => name.Contains("Wage", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(leaks, name => name.Contains("Rate", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(leaks, name => name.Contains("Cost", StringComparison.OrdinalIgnoreCase));
    }
}
