namespace BuildZync.Domain.Modules.PlanningQuality.Execution;

public static class ExecutionErrorCode
{
    public const string InvalidTransition = "EXEC_INVALID_TRANSITION";
    public const string ProgressOutOfRange = "EXEC_PROGRESS_OUT_OF_RANGE";
    public const string ProgressInconsistentWithStatus = "EXEC_PROGRESS_STATUS_MISMATCH";
    public const string DoubleCount = "EXEC_DOUBLE_COUNT";
    public const string StaleRevision = "EXEC_STALE_REVISION";
    public const string AssignmentRequired = "EXEC_ASSIGNMENT_REQUIRED";
    public const string AlreadyAssigned = "EXEC_ALREADY_ASSIGNED";
    public const string ReasonRequired = "EXEC_REASON_REQUIRED";
    public const string MilestoneLocked = "EXEC_MILESTONE_LOCKED";
}
