namespace BuildZync.Domain.Modules.PlanningQuality.Execution;

/// <summary>Mutable-facing snapshot of task lifecycle fields used by M4-02 domain services.</summary>
public sealed record TaskExecutionState(
    Guid TaskId,
    Guid ProjectId,
    Guid MilestoneId,
    Guid? AssignedToUserId,
    ProjectTaskStatus Status,
    int CompletionPct,
    long RowVersion)
{
    public static TaskExecutionState CreateNew(
        Guid taskId,
        Guid projectId,
        Guid milestoneId) =>
        new(taskId, projectId, milestoneId, null, ProjectTaskStatus.NotStarted, 0, 1);
}
