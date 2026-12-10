namespace BuildZync.Domain.Modules.PlanningQuality.Forecasting;

public sealed record ForecastBaselineComparison(
    Guid BaselineSnapshotId,
    Guid CurrentSnapshotId,
    string BaselineContentHash,
    string CurrentContentHash,
    bool ContentUnchanged,
    IReadOnlyList<TaskForecastDelta> TaskDeltas);
