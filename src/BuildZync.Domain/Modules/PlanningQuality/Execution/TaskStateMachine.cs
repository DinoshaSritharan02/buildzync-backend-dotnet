namespace BuildZync.Domain.Modules.PlanningQuality.Execution;

/// <summary>Auth-independent allowed transitions for <see cref="ProjectTaskStatus"/>.</summary>
public static class TaskStateMachine
{
    private static readonly HashSet<(ProjectTaskStatus From, ProjectTaskStatus To)> Allowed =
    [
        (ProjectTaskStatus.NotStarted, ProjectTaskStatus.InProgress),
        (ProjectTaskStatus.NotStarted, ProjectTaskStatus.Blocked),
        (ProjectTaskStatus.InProgress, ProjectTaskStatus.ReadyForInspection),
        (ProjectTaskStatus.InProgress, ProjectTaskStatus.Blocked),
        (ProjectTaskStatus.ReadyForInspection, ProjectTaskStatus.Completed),
        (ProjectTaskStatus.ReadyForInspection, ProjectTaskStatus.InProgress), // return / rework
        (ProjectTaskStatus.ReadyForInspection, ProjectTaskStatus.Blocked),
        (ProjectTaskStatus.Blocked, ProjectTaskStatus.InProgress),
        (ProjectTaskStatus.Blocked, ProjectTaskStatus.NotStarted),
        (ProjectTaskStatus.Completed, ProjectTaskStatus.InProgress) // reopen
    ];

    public static bool CanTransition(ProjectTaskStatus from, ProjectTaskStatus to) =>
        from == to || Allowed.Contains((from, to));

    public static ExecutionResult<ProjectTaskStatus> EnsureTransition(ProjectTaskStatus from, ProjectTaskStatus to)
    {
        if (CanTransition(from, to))
            return ExecutionResult<ProjectTaskStatus>.Ok(to);

        return ExecutionResult<ProjectTaskStatus>.Fail(
            ExecutionErrorCode.InvalidTransition,
            $"Task transition {from} → {to} is not allowed.");
    }

    public static TaskStateEventType EventTypeFor(ProjectTaskStatus from, ProjectTaskStatus to) =>
        (from, to) switch
        {
            (_, ProjectTaskStatus.ReadyForInspection) => TaskStateEventType.Submit,
            (ProjectTaskStatus.ReadyForInspection, ProjectTaskStatus.Completed) => TaskStateEventType.Accept,
            (ProjectTaskStatus.ReadyForInspection, ProjectTaskStatus.InProgress) => TaskStateEventType.Return,
            (ProjectTaskStatus.Completed, ProjectTaskStatus.InProgress) => TaskStateEventType.Reopen,
            (_, ProjectTaskStatus.Blocked) => TaskStateEventType.Block,
            (ProjectTaskStatus.Blocked, _) => TaskStateEventType.Unblock,
            _ => TaskStateEventType.Review
        };
}
