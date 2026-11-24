using BuildZync.Contracts.Common;
using BuildZync.Contracts.Modules.ActiveProject;
using BuildZync.Domain.Common;

namespace BuildZync.Application.TestSupport;

/// <summary>
/// Synthetic ACTIVE project graph for Dev2/Dev4/Dev6 unit tests (M0-10).
/// Production hosts must not register this fixture as live Auth or activation.
/// </summary>
public static class ActiveProjectSyntheticFixture
{
    public const string FixtureName = "colombo-villa-active-v1";

    /// <summary>New independent access directory per test; never a real session store.</summary>
    public static Dictionary<Guid, SyntheticActorAccess> CreateAccessDirectory() => new()
    {
        [SyntheticFixtureIds.OwnerUserId] = new(ActorRole.ProjectOwner, true, [], [SyntheticFixtureIds.ProjectId]),
        [SyntheticFixtureIds.ContractorPmUserId] = new(ActorRole.ContractorPm, true,
            [SyntheticFixtureIds.OrganisationId], [SyntheticFixtureIds.ProjectId]),
        [SyntheticFixtureIds.SupervisorUserId] = new(ActorRole.SiteSupervisor, true,
            [SyntheticFixtureIds.OrganisationId], [SyntheticFixtureIds.ProjectId]),
        [SyntheticFixtureIds.UnassignedSupervisorUserId] = new(ActorRole.SiteSupervisor, true,
            [SyntheticFixtureIds.OrganisationId], []),
        [SyntheticFixtureIds.AdminUserId] = new(ActorRole.PlatformAdmin, true, [], [])
    };

    public static ActiveProjectSnapshotDto ColomboVilla { get; } = new(
        ProjectId: SyntheticFixtureIds.ProjectId,
        Title: "Colombo Villa — Synthetic ACTIVE",
        District: "Colombo",
        LifecycleStatus: nameof(ProjectLifecycleStatus.Active),
        OrganisationId: SyntheticFixtureIds.OrganisationId,
        OwnerUserId: SyntheticFixtureIds.OwnerUserId,
        ContractorPmUserId: SyntheticFixtureIds.ContractorPmUserId,
        AssignedSupervisorUserId: SyntheticFixtureIds.SupervisorUserId,
        ContractValue: MoneyAmountDto.Lkr(4_500_000_000L), // LKR 45,000,000.00 as minor units
        ReportedProgressPercent: 42,
        PublishedProgressPercent: 38,
        OwnerAcceptedProgressPercent: 30,
        Milestones:
        [
            new ActiveMilestoneSummaryDto(
                SyntheticFixtureIds.FoundationMilestoneId,
                "Foundation & Earthworks",
                "InProgress",
                1),
            new ActiveMilestoneSummaryDto(
                SyntheticFixtureIds.SuperstructureMilestoneId,
                "Superstructure",
                "Pending",
                2)
        ]);

    public static ActorContext Owner() =>
        new(
            SyntheticFixtureIds.OwnerUserId,
            ActorRole.ProjectOwner,
            OrganisationId: null,
            AssignedProjectIds: [SyntheticFixtureIds.ProjectId],
            MfaVerified: false);

    public static ActorContext ContractorPm() =>
        new(
            SyntheticFixtureIds.ContractorPmUserId,
            ActorRole.ContractorPm,
            SyntheticFixtureIds.OrganisationId,
            AssignedProjectIds: [SyntheticFixtureIds.ProjectId],
            MfaVerified: false);

    public static ActorContext AssignedSupervisor() =>
        new(
            SyntheticFixtureIds.SupervisorUserId,
            ActorRole.SiteSupervisor,
            SyntheticFixtureIds.OrganisationId,
            AssignedProjectIds: [SyntheticFixtureIds.ProjectId],
            MfaVerified: false);

    public static ActorContext UnassignedSupervisor() =>
        new(
            SyntheticFixtureIds.UnassignedSupervisorUserId,
            ActorRole.SiteSupervisor,
            SyntheticFixtureIds.OrganisationId,
            AssignedProjectIds: [],
            MfaVerified: false);

    public static ActorContext PlatformAdminWithMfa() =>
        new(
            SyntheticFixtureIds.AdminUserId,
            ActorRole.PlatformAdmin,
            OrganisationId: null,
            AssignedProjectIds: [],
            MfaVerified: true);

    public static ActorContext PlatformAdminWithoutMfa() =>
        PlatformAdminWithMfa() with { MfaVerified = false };
}
