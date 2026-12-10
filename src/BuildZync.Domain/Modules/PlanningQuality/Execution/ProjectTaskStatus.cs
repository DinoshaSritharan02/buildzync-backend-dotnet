namespace BuildZync.Domain.Modules.PlanningQuality.Execution;

/// <summary>DB v3.2 T20 <c>project_tasks.status</c>.</summary>
public enum ProjectTaskStatus
{
    NotStarted = 0,
    InProgress = 1,
    ReadyForInspection = 2,
    Completed = 3,
    Blocked = 4
}
