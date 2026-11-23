namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>
/// Owner published-only planning/progress projection (M4-04).
/// No PM-internal wages, rates or costs.
/// </summary>
public sealed record OwnerTaskPlanningDto(
    Guid TaskId,
    Guid ProjectId,
    Guid MilestoneId,
    string Title,
    string Status,
    int PublishedCompletionPct);
