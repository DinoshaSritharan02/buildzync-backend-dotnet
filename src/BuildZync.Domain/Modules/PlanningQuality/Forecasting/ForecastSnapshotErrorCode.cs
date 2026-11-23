namespace BuildZync.Domain.Modules.PlanningQuality.Forecasting;

public static class ForecastSnapshotErrorCode
{
    public const string AiForecastDisabled = "FORECAST_AI_DISABLED";
    public const string IntegrityMismatch = "FORECAST_INTEGRITY_MISMATCH";
    public const string BaselineAlreadyLocked = "FORECAST_BASELINE_LOCKED";
    public const string BaselineNotFound = "FORECAST_BASELINE_NOT_FOUND";
    public const string EmptyTaskSet = "FORECAST_EMPTY_TASK_SET";
    public const string DuplicateTaskInSnapshot = "FORECAST_DUPLICATE_TASK";
    public const string CrossProjectTask = "FORECAST_CROSS_PROJECT";
    public const string RevisionGap = "FORECAST_REVISION_GAP";
}
