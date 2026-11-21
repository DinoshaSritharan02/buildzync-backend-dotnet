namespace BuildZync.Domain.Modules.PlanningQuality.Execution;

public static class OptimisticConcurrency
{
    public static ExecutionResult<long> EnsureExpected(long expectedRowVersion, long actualRowVersion)
    {
        if (expectedRowVersion != actualRowVersion)
        {
            return ExecutionResult<long>.Fail(
                ExecutionErrorCode.StaleRevision,
                $"Stale revision: expected row_version {expectedRowVersion}, actual {actualRowVersion}.");
        }

        return ExecutionResult<long>.Ok(actualRowVersion + 1);
    }
}
