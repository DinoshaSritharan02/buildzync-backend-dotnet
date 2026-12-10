using BuildZync.Application.Features.PlanningQuality;

namespace BuildZync.Application.TestSupport;

/// <summary>Synthetic WBS tasks for Active Project HTTP integration (Testing fixtures only).</summary>
public static class SyntheticPlanningFixture
{
    public static readonly Guid FoundationColumnTaskId =
        Guid.Parse("a1111111-1111-4111-8111-111111111111");

    public static readonly Guid FoundationSlabTaskId =
        Guid.Parse("a2222222-2222-4222-8222-222222222222");

    public static readonly Guid SuperstructureBeamTaskId =
        Guid.Parse("a3333333-3333-4333-8333-333333333333");

    public static IReadOnlyList<TaskPlanningSource> AllTasks { get; } =
    [
        new(
            FoundationColumnTaskId,
            SyntheticFixtureIds.ProjectId,
            SyntheticFixtureIds.FoundationMilestoneId,
            "FND-COL-01",
            "Ground Floor Column Concrete Work",
            "InProgress",
            CompletionPct: 100,
            PublishedToOwner: true,
            AssignedToUserId: SyntheticFixtureIds.SupervisorUserId,
            InternalLabourRateMinorUnits: 250000,
            InternalCostMinorUnits: 1_500_000,
            WageTotalMinorUnits: 800_000,
            MarginMinorUnits: 200_000),
        new(
            FoundationSlabTaskId,
            SyntheticFixtureIds.ProjectId,
            SyntheticFixtureIds.FoundationMilestoneId,
            "FND-SLB-01",
            "Ground Floor Slab Pour",
            "InProgress",
            CompletionPct: 40,
            PublishedToOwner: false,
            AssignedToUserId: SyntheticFixtureIds.SupervisorUserId,
            InternalLabourRateMinorUnits: 220000,
            InternalCostMinorUnits: 900_000,
            WageTotalMinorUnits: 400_000,
            MarginMinorUnits: 100_000),
        new(
            SuperstructureBeamTaskId,
            SyntheticFixtureIds.ProjectId,
            SyntheticFixtureIds.SuperstructureMilestoneId,
            "SUP-BEM-01",
            "First Floor Beam Formwork",
            "Pending",
            CompletionPct: 0,
            PublishedToOwner: false,
            AssignedToUserId: SyntheticFixtureIds.SupervisorUserId,
            InternalLabourRateMinorUnits: 210000,
            InternalCostMinorUnits: 700_000,
            WageTotalMinorUnits: 350_000,
            MarginMinorUnits: 80_000)
    ];
}
