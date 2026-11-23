namespace BuildZync.Domain.Modules.PlanningQuality.Execution;

public sealed record MilestoneExecutionState(
    Guid MilestoneId,
    Guid ProjectId,
    MilestoneStatus Status,
    bool IsLocked,
    long RowVersion)
{
    public static MilestoneExecutionState CreateNew(Guid milestoneId, Guid projectId) =>
        new(milestoneId, projectId, MilestoneStatus.NotStarted, IsLocked: false, RowVersion: 1);
}
