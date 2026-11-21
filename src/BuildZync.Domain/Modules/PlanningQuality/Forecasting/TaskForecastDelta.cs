using BuildZync.Domain.Modules.PlanningQuality.Execution;

namespace BuildZync.Domain.Modules.PlanningQuality.Forecasting;

public sealed record TaskForecastDelta(
    Guid TaskId,
    ProjectTaskStatus? BaselineStatus,
    ProjectTaskStatus? CurrentStatus,
    int? BaselineCompletionPct,
    int? CurrentCompletionPct,
    int CompletionPctDelta,
    int? PlannedEndSlipDays,
    bool AddedSinceBaseline,
    bool MissingFromCurrent);
