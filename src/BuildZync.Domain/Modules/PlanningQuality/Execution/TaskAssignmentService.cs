namespace BuildZync.Domain.Modules.PlanningQuality.Execution;

/// <summary>Auth-independent task assignee mutations (M4-02). Caller supplies opaque user ids.</summary>
public static class TaskAssignmentService
{
    public static ExecutionResult<TaskLifecycleChange> Assign(
        TaskExecutionState current,
        Guid assigneeUserId,
        Guid actorUserId,
        long expectedRowVersion,
        DateTimeOffset occurredAt,
        Guid? eventId = null)
    {
        var version = OptimisticConcurrency.EnsureExpected(expectedRowVersion, current.RowVersion);
        if (!version.IsSuccess)
            return ExecutionResult<TaskLifecycleChange>.Fail(version.Error!.Code, version.Error.Message);

        if (current.Status == ProjectTaskStatus.Completed)
        {
            return ExecutionResult<TaskLifecycleChange>.Fail(
                ExecutionErrorCode.InvalidTransition,
                "Cannot reassign a Completed task; reopen first.");
        }

        if (current.AssignedToUserId == assigneeUserId)
        {
            return ExecutionResult<TaskLifecycleChange>.Fail(
                ExecutionErrorCode.AlreadyAssigned,
                $"Task '{current.TaskId}' is already assigned to '{assigneeUserId}'.");
        }

        var next = current with
        {
            AssignedToUserId = assigneeUserId,
            RowVersion = version.Value
        };

        var audit = new TaskStateEvent(
            eventId ?? Guid.NewGuid(),
            current.TaskId,
            current.ProjectId,
            TaskStateEventType.Assign,
            current.Status,
            current.Status,
            actorUserId,
            Reason: null,
            occurredAt,
            CompletionPct: current.CompletionPct,
            AssignedToUserId: assigneeUserId);

        return ExecutionResult<TaskLifecycleChange>.Ok(new TaskLifecycleChange(next, audit));
    }

    public static ExecutionResult<TaskLifecycleChange> Unassign(
        TaskExecutionState current,
        Guid actorUserId,
        long expectedRowVersion,
        DateTimeOffset occurredAt,
        Guid? eventId = null)
    {
        var version = OptimisticConcurrency.EnsureExpected(expectedRowVersion, current.RowVersion);
        if (!version.IsSuccess)
            return ExecutionResult<TaskLifecycleChange>.Fail(version.Error!.Code, version.Error.Message);

        if (current.AssignedToUserId is null)
        {
            return ExecutionResult<TaskLifecycleChange>.Fail(
                ExecutionErrorCode.AssignmentRequired,
                $"Task '{current.TaskId}' has no assignee to clear.");
        }

        if (current.Status is ProjectTaskStatus.InProgress or ProjectTaskStatus.ReadyForInspection)
        {
            return ExecutionResult<TaskLifecycleChange>.Fail(
                ExecutionErrorCode.InvalidTransition,
                "Cannot unassign while task is InProgress or ReadyForInspection.");
        }

        var next = current with
        {
            AssignedToUserId = null,
            RowVersion = version.Value
        };

        var audit = new TaskStateEvent(
            eventId ?? Guid.NewGuid(),
            current.TaskId,
            current.ProjectId,
            TaskStateEventType.Assign,
            current.Status,
            current.Status,
            actorUserId,
            Reason: "unassign",
            occurredAt,
            CompletionPct: current.CompletionPct,
            AssignedToUserId: null);

        return ExecutionResult<TaskLifecycleChange>.Ok(new TaskLifecycleChange(next, audit));
    }
}
