using BuildZync.Domain.Modules.PlanningQuality.Execution;

namespace BuildZync.Domain.Modules.PlanningQuality.Forecasting;

/// <summary>Forecast-ready task fields captured into an immutable snapshot (no AI inference).</summary>
public sealed record TaskForecastInput(
    Guid TaskId,
    Guid ProjectId,
    Guid MilestoneId,
    ProjectTaskStatus Status,
    int CompletionPct,
    DateOnly PlannedStartDate,
    DateOnly PlannedEndDate,
    DateOnly? BaselineCompletionDate,
    long SourceRowVersion);
