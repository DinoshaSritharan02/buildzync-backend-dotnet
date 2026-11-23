namespace BuildZync.Domain.Modules.PlanningQuality.Execution;

/// <summary>Milestone status transitions with lock + optimistic concurrency (M4-02).</summary>
public static class MilestoneLifecycleService
{
    public static ExecutionResult<MilestoneLifecycleChange> Transition(
        MilestoneExecutionState current,
        MilestoneStatus toStatus,
        long expectedRowVersion)
    {
        if (current.IsLocked)
        {
            return ExecutionResult<MilestoneLifecycleChange>.Fail(
                ExecutionErrorCode.MilestoneLocked,
                $"Milestone '{current.MilestoneId}' is locked after claim billing.");
        }

        var version = OptimisticConcurrency.EnsureExpected(expectedRowVersion, current.RowVersion);
        if (!version.IsSuccess)
            return ExecutionResult<MilestoneLifecycleChange>.Fail(version.Error!.Code, version.Error.Message);

        if (current.Status == toStatus)
        {
            return ExecutionResult<MilestoneLifecycleChange>.Fail(
                ExecutionErrorCode.InvalidTransition,
                $"Milestone is already in status {toStatus}.");
        }

        var transition = MilestoneStateMachine.EnsureTransition(current.Status, toStatus);
        if (!transition.IsSuccess)
            return ExecutionResult<MilestoneLifecycleChange>.Fail(transition.Error!.Code, transition.Error.Message);

        var next = current with
        {
            Status = toStatus,
            RowVersion = version.Value
        };

        return ExecutionResult<MilestoneLifecycleChange>.Ok(new MilestoneLifecycleChange(next));
    }
}
