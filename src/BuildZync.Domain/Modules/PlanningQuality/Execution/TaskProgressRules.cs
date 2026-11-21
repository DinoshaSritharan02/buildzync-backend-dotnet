namespace BuildZync.Domain.Modules.PlanningQuality.Execution;

/// <summary>Progress input guards: range 0–100 and status consistency (M4-02).</summary>
public static class TaskProgressRules
{
    public static ExecutionResult<int> EnsureValid(int completionPct, ProjectTaskStatus status)
    {
        if (completionPct is < 0 or > 100)
        {
            return ExecutionResult<int>.Fail(
                ExecutionErrorCode.ProgressOutOfRange,
                $"completion_pct {completionPct} is outside 0–100.");
        }

        if (status == ProjectTaskStatus.NotStarted && completionPct != 0)
        {
            return ExecutionResult<int>.Fail(
                ExecutionErrorCode.ProgressInconsistentWithStatus,
                "NotStarted tasks must have completion_pct 0.");
        }

        if (status == ProjectTaskStatus.Completed && completionPct != 100)
        {
            return ExecutionResult<int>.Fail(
                ExecutionErrorCode.ProgressInconsistentWithStatus,
                "Completed tasks must have completion_pct 100.");
        }

        if (status == ProjectTaskStatus.InProgress && completionPct is 0 or 100)
        {
            return ExecutionResult<int>.Fail(
                ExecutionErrorCode.ProgressInconsistentWithStatus,
                "InProgress tasks must have completion_pct between 1 and 99.");
        }

        if (status == ProjectTaskStatus.ReadyForInspection && completionPct != 100)
        {
            return ExecutionResult<int>.Fail(
                ExecutionErrorCode.ProgressInconsistentWithStatus,
                "ReadyForInspection tasks must have completion_pct 100.");
        }

        return ExecutionResult<int>.Ok(completionPct);
    }

    /// <summary>Default pct applied when entering a status if caller does not supply one.</summary>
    public static int DefaultPctFor(ProjectTaskStatus status) =>
        status switch
        {
            ProjectTaskStatus.NotStarted => 0,
            ProjectTaskStatus.Completed => 100,
            ProjectTaskStatus.ReadyForInspection => 100,
            ProjectTaskStatus.InProgress => 1,
            ProjectTaskStatus.Blocked => 0, // preserve caller override preferred
            _ => 0
        };
}
