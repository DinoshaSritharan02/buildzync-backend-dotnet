namespace BuildZync.Domain.Modules.PlanningQuality.Forecasting;

/// <summary>
/// Creates forecast-ready baseline/revision snapshots with integrity hashes (M4-08).
/// Does not invoke AI prediction models.
/// </summary>
public static class TaskForecastSnapshotService
{
    public static ForecastSnapshotResult<TaskForecastSnapshot> CreateBaseline(
        Guid organisationId,
        Guid projectId,
        Guid capturedByUserId,
        DateTimeOffset capturedAt,
        IReadOnlyList<TaskForecastInput> tasks,
        string notes = "baseline",
        Guid? snapshotId = null)
    {
        var validated = ValidateInputs(projectId, tasks);
        if (!validated.IsSuccess)
            return ForecastSnapshotResult<TaskForecastSnapshot>.Fail(validated.Error!.Code, validated.Error.Message);

        var entries = ToEntries(tasks);
        var hash = ForecastSnapshotIntegrity.ComputeContentHash(projectId, entries);
        var revision = new ForecastRevisionMetadata(
            RevisionNumber: 1,
            BaselineSnapshotId: null,
            IsBaseline: true,
            capturedAt,
            capturedByUserId,
            hash,
            notes);

        var id = snapshotId ?? Guid.NewGuid();
        var snapshot = new TaskForecastSnapshot(
            id,
            organisationId,
            projectId,
            revision with { BaselineSnapshotId = id },
            entries);

        return ForecastSnapshotResult<TaskForecastSnapshot>.Ok(snapshot);
    }

    public static ForecastSnapshotResult<TaskForecastSnapshot> CreateRevision(
        TaskForecastSnapshot baseline,
        Guid capturedByUserId,
        DateTimeOffset capturedAt,
        IReadOnlyList<TaskForecastInput> tasks,
        int expectedNextRevisionNumber,
        string notes = "revision",
        Guid? snapshotId = null)
    {
        if (!baseline.Revision.IsBaseline)
        {
            return ForecastSnapshotResult<TaskForecastSnapshot>.Fail(
                ForecastSnapshotErrorCode.BaselineNotFound,
                "Parent snapshot must be a locked baseline.");
        }

        if (expectedNextRevisionNumber < 2)
        {
            return ForecastSnapshotResult<TaskForecastSnapshot>.Fail(
                ForecastSnapshotErrorCode.RevisionGap,
                "Revision number must be >= 2 for non-baseline snapshots.");
        }

        var validated = ValidateInputs(baseline.ProjectId, tasks);
        if (!validated.IsSuccess)
            return ForecastSnapshotResult<TaskForecastSnapshot>.Fail(validated.Error!.Code, validated.Error.Message);

        var entries = ToEntries(tasks);
        var hash = ForecastSnapshotIntegrity.ComputeContentHash(baseline.ProjectId, entries);
        var revision = new ForecastRevisionMetadata(
            expectedNextRevisionNumber,
            baseline.SnapshotId,
            IsBaseline: false,
            capturedAt,
            capturedByUserId,
            hash,
            notes);

        var snapshot = new TaskForecastSnapshot(
            snapshotId ?? Guid.NewGuid(),
            baseline.OrganisationId,
            baseline.ProjectId,
            revision,
            entries);

        return ForecastSnapshotResult<TaskForecastSnapshot>.Ok(snapshot);
    }

    /// <summary>Blocks attempts to materialise AI prediction outputs while the gate is off.</summary>
    public static ForecastSnapshotResult RejectAiPredictionRequest() =>
        ForecastCapabilityGate.EnsureAiForecastExecutionBlocked();

    private static ForecastSnapshotResult ValidateInputs(
        Guid projectId,
        IReadOnlyList<TaskForecastInput> tasks)
    {
        if (tasks.Count == 0)
        {
            return ForecastSnapshotResult.Fail(
                ForecastSnapshotErrorCode.EmptyTaskSet,
                "Forecast-ready snapshot requires at least one task.");
        }

        var seen = new HashSet<Guid>();
        foreach (var task in tasks)
        {
            if (task.ProjectId != projectId)
            {
                return ForecastSnapshotResult.Fail(
                    ForecastSnapshotErrorCode.CrossProjectTask,
                    $"Task '{task.TaskId}' belongs to project '{task.ProjectId}', expected '{projectId}'.");
            }

            if (!seen.Add(task.TaskId))
            {
                return ForecastSnapshotResult.Fail(
                    ForecastSnapshotErrorCode.DuplicateTaskInSnapshot,
                    $"Task '{task.TaskId}' appears more than once in snapshot inputs.");
            }
        }

        return ForecastSnapshotResult.Ok();
    }

    private static IReadOnlyList<TaskForecastSnapshotEntry> ToEntries(
        IReadOnlyList<TaskForecastInput> tasks) =>
        tasks
            .OrderBy(t => t.TaskId)
            .Select(t => new TaskForecastSnapshotEntry(
                t.TaskId,
                t.MilestoneId,
                t.Status,
                t.CompletionPct,
                t.PlannedStartDate,
                t.PlannedEndDate,
                t.BaselineCompletionDate,
                t.SourceRowVersion))
            .ToList();
}
