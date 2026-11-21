using BuildZync.Domain.Modules.PlanningQuality.Execution;

namespace BuildZync.Domain.Modules.PlanningQuality.Forecasting;

public sealed record TaskForecastSnapshotEntry(
    Guid TaskId,
    Guid MilestoneId,
    ProjectTaskStatus Status,
    int CompletionPct,
    DateOnly PlannedStartDate,
    DateOnly PlannedEndDate,
    DateOnly? BaselineCompletionDate,
    long SourceRowVersion);
