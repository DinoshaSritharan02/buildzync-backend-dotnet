namespace BuildZync.Domain.Modules.PlanningQuality.Forecasting;

/// <summary>Stable historical comparison of a revision against a locked baseline (M4-08).</summary>
public static class ForecastBaselineComparer
{
    public static ForecastSnapshotResult<ForecastBaselineComparison> Compare(
        TaskForecastSnapshot baseline,
        TaskForecastSnapshot current)
    {
        if (!baseline.Revision.IsBaseline)
        {
            return ForecastSnapshotResult<ForecastBaselineComparison>.Fail(
                ForecastSnapshotErrorCode.BaselineNotFound,
                "Left-hand snapshot is not a baseline.");
        }

        var baselineIntegrity = ForecastSnapshotIntegrity.Verify(baseline);
        if (!baselineIntegrity.IsSuccess)
        {
            return ForecastSnapshotResult<ForecastBaselineComparison>.Fail(
                baselineIntegrity.Error!.Code,
                baselineIntegrity.Error.Message);
        }

        var currentIntegrity = ForecastSnapshotIntegrity.Verify(current);
        if (!currentIntegrity.IsSuccess)
        {
            return ForecastSnapshotResult<ForecastBaselineComparison>.Fail(
                currentIntegrity.Error!.Code,
                currentIntegrity.Error.Message);
        }

        if (baseline.ProjectId != current.ProjectId)
        {
            return ForecastSnapshotResult<ForecastBaselineComparison>.Fail(
                ForecastSnapshotErrorCode.CrossProjectTask,
                "Baseline and current snapshots must share the same project.");
        }

        var baselineTasks = baseline.Tasks.ToDictionary(t => t.TaskId);
        var currentTasks = current.Tasks.ToDictionary(t => t.TaskId);
        var deltas = new List<TaskForecastDelta>();

        foreach (var id in baselineTasks.Keys.Union(currentTasks.Keys).OrderBy(x => x))
        {
            baselineTasks.TryGetValue(id, out var b);
            currentTasks.TryGetValue(id, out var c);

            if (b is null && c is not null)
            {
                deltas.Add(new TaskForecastDelta(
                    id, null, c.Status, null, c.CompletionPct, c.CompletionPct,
                    PlannedEndSlipDays: null, AddedSinceBaseline: true, MissingFromCurrent: false));
                continue;
            }

            if (b is not null && c is null)
            {
                deltas.Add(new TaskForecastDelta(
                    id, b.Status, null, b.CompletionPct, null, -b.CompletionPct,
                    PlannedEndSlipDays: null, AddedSinceBaseline: false, MissingFromCurrent: true));
                continue;
            }

            var slipDays = c!.PlannedEndDate.DayNumber - b!.PlannedEndDate.DayNumber;
            deltas.Add(new TaskForecastDelta(
                id,
                b.Status,
                c.Status,
                b.CompletionPct,
                c.CompletionPct,
                c.CompletionPct - b.CompletionPct,
                slipDays,
                AddedSinceBaseline: false,
                MissingFromCurrent: false));
        }

        var comparison = new ForecastBaselineComparison(
            baseline.SnapshotId,
            current.SnapshotId,
            baseline.Revision.ContentHash,
            current.Revision.ContentHash,
            ContentUnchanged: baseline.Revision.ContentHash == current.Revision.ContentHash,
            deltas);

        return ForecastSnapshotResult<ForecastBaselineComparison>.Ok(comparison);
    }
}
