namespace BuildZync.Domain.Modules.PlanningQuality.Forecasting;

/// <summary>
/// M4-08 gate: snapshots + revision metadata are allowed; AI forecast execution stays off
/// until product/privacy UX approval (DB v3.2 AI 13/14 conditional).
/// </summary>
public static class ForecastCapabilityGate
{
    /// <summary>Hard-off until explicit approval flips this in a later gated milestone.</summary>
    public static bool AiForecastsEnabled { get; } = false;

    public static ForecastSnapshotResult EnsureAiForecastExecutionBlocked()
    {
        if (AiForecastsEnabled)
            return ForecastSnapshotResult.Ok();

        return ForecastSnapshotResult.Fail(
            ForecastSnapshotErrorCode.AiForecastDisabled,
            "AI cost/schedule forecasts are feature-gated off; only forecast-ready snapshots are allowed.");
    }
}
