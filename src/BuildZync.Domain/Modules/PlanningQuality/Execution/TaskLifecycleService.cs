namespace BuildZync.Domain.Modules.PlanningQuality.Execution;

/// <summary>
/// Task status transitions, progress updates and audit events (M4-02). Auth-independent.
/// </summary>
public static class TaskLifecycleService
{
    public static ExecutionResult<TaskLifecycleChange> Transition(
        TaskExecutionState current,
        ProjectTaskStatus toStatus,
        Guid actorUserId,
        long expectedRowVersion,
        DateTimeOffset occurredAt,
        string? reason = null,
        int? completionPct = null,
        Guid? eventId = null)
    {
        var version = OptimisticConcurrency.EnsureExpected(expectedRowVersion, current.RowVersion);
        if (!version.IsSuccess)
            return ExecutionResult<TaskLifecycleChange>.Fail(version.Error!.Code, version.Error.Message);

        if (current.Status == toStatus)
        {
            return ExecutionResult<TaskLifecycleChange>.Fail(
                ExecutionErrorCode.InvalidTransition,
                $"Task is already in status {toStatus}.");
        }

        var transition = TaskStateMachine.EnsureTransition(current.Status, toStatus);
        if (!transition.IsSuccess)
            return ExecutionResult<TaskLifecycleChange>.Fail(transition.Error!.Code, transition.Error.Message);

        var eventType = TaskStateMachine.EventTypeFor(current.Status, toStatus);
        if (eventType is TaskStateEventType.Return or TaskStateEventType.Reopen
            && string.IsNullOrWhiteSpace(reason))
        {
            return ExecutionResult<TaskLifecycleChange>.Fail(
                ExecutionErrorCode.ReasonRequired,
                $"Reason is mandatory for {eventType}.");
        }

        if (toStatus is ProjectTaskStatus.InProgress or ProjectTaskStatus.ReadyForInspection
            && current.AssignedToUserId is null)
        {
            return ExecutionResult<TaskLifecycleChange>.Fail(
                ExecutionErrorCode.AssignmentRequired,
                "Task must be assigned before InProgress or ReadyForInspection.");
        }

        var pct = completionPct ?? ResolvePctAfterTransition(current.CompletionPct, toStatus);
        var pctCheck = TaskProgressRules.EnsureValid(pct, toStatus);
        if (!pctCheck.IsSuccess)
            return ExecutionResult<TaskLifecycleChange>.Fail(pctCheck.Error!.Code, pctCheck.Error.Message);

        var next = current with
        {
            Status = toStatus,
            CompletionPct = pct,
            RowVersion = version.Value
        };

        var audit = new TaskStateEvent(
            eventId ?? Guid.NewGuid(),
            current.TaskId,
            current.ProjectId,
            eventType,
            current.Status,
            toStatus,
            actorUserId,
            reason,
            occurredAt,
            pct,
            current.AssignedToUserId);

        return ExecutionResult<TaskLifecycleChange>.Ok(new TaskLifecycleChange(next, audit));
    }

    public static ExecutionResult<TaskLifecycleChange> UpdateProgress(
        TaskExecutionState current,
        int completionPct,
        Guid actorUserId,
        long expectedRowVersion,
        DateTimeOffset occurredAt,
        Guid? eventId = null)
    {
        var version = OptimisticConcurrency.EnsureExpected(expectedRowVersion, current.RowVersion);
        if (!version.IsSuccess)
            return ExecutionResult<TaskLifecycleChange>.Fail(version.Error!.Code, version.Error.Message);

        if (current.Status is ProjectTaskStatus.NotStarted or ProjectTaskStatus.Completed)
        {
            return ExecutionResult<TaskLifecycleChange>.Fail(
                ExecutionErrorCode.InvalidTransition,
                $"Cannot update progress while status is {current.Status}.");
        }

        var pctCheck = TaskProgressRules.EnsureValid(completionPct, current.Status);
        if (!pctCheck.IsSuccess)
            return ExecutionResult<TaskLifecycleChange>.Fail(pctCheck.Error!.Code, pctCheck.Error.Message);

        if (completionPct == current.CompletionPct)
        {
            return ExecutionResult<TaskLifecycleChange>.Fail(
                ExecutionErrorCode.DoubleCount,
                "Identical progress update would double-count the same completion_pct.");
        }

        var next = current with
        {
            CompletionPct = completionPct,
            RowVersion = version.Value
        };

        var audit = new TaskStateEvent(
            eventId ?? Guid.NewGuid(),
            current.TaskId,
            current.ProjectId,
            TaskStateEventType.Progress,
            current.Status,
            current.Status,
            actorUserId,
            Reason: null,
            occurredAt,
            completionPct,
            current.AssignedToUserId);

        return ExecutionResult<TaskLifecycleChange>.Ok(new TaskLifecycleChange(next, audit));
    }

    private static int ResolvePctAfterTransition(int currentPct, ProjectTaskStatus toStatus) =>
        toStatus switch
        {
            ProjectTaskStatus.NotStarted => 0,
            ProjectTaskStatus.Completed => 100,
            ProjectTaskStatus.ReadyForInspection => 100,
            ProjectTaskStatus.InProgress when currentPct is 0 or 100 => 1,
            ProjectTaskStatus.InProgress => currentPct,
            ProjectTaskStatus.Blocked => currentPct,
            _ => currentPct
        };
}
