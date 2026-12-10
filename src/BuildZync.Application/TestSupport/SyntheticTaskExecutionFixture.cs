using BuildZync.Domain.Modules.PlanningQuality.Execution;

namespace BuildZync.Application.TestSupport;

/// <summary>Synthetic task/milestone execution states for HTTP integration.</summary>
public static class SyntheticTaskExecutionFixture
{
    public static IReadOnlyList<TaskExecutionState> SeedTasks { get; } =
    [
        new(
            SyntheticPlanningFixture.FoundationColumnTaskId,
            SyntheticFixtureIds.ProjectId,
            SyntheticFixtureIds.FoundationMilestoneId,
            SyntheticFixtureIds.SupervisorUserId,
            ProjectTaskStatus.InProgress,
            CompletionPct: 80,
            RowVersion: 1),
        new(
            SyntheticPlanningFixture.FoundationSlabTaskId,
            SyntheticFixtureIds.ProjectId,
            SyntheticFixtureIds.FoundationMilestoneId,
            SyntheticFixtureIds.SupervisorUserId,
            ProjectTaskStatus.InProgress,
            CompletionPct: 40,
            RowVersion: 1),
        new(
            SyntheticPlanningFixture.SuperstructureBeamTaskId,
            SyntheticFixtureIds.ProjectId,
            SyntheticFixtureIds.SuperstructureMilestoneId,
            SyntheticFixtureIds.SupervisorUserId,
            ProjectTaskStatus.NotStarted,
            CompletionPct: 0,
            RowVersion: 1)
    ];

    public static IReadOnlyList<MilestoneExecutionState> SeedMilestones { get; } =
    [
        new(
            SyntheticFixtureIds.FoundationMilestoneId,
            SyntheticFixtureIds.ProjectId,
            MilestoneStatus.UnderReview,
            IsLocked: false,
            RowVersion: 1),
        new(
            SyntheticFixtureIds.SuperstructureMilestoneId,
            SyntheticFixtureIds.ProjectId,
            MilestoneStatus.InProgress,
            IsLocked: false,
            RowVersion: 1)
    ];
}
