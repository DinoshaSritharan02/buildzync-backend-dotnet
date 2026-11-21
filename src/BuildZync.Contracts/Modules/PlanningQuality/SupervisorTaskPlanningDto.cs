namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>
/// Supervisor assigned-project projection (M4-04).
/// Intentionally omits wages, labour rates, margins and internal costs.
/// </summary>
public sealed record SupervisorTaskPlanningDto(
    Guid TaskId,
    Guid ProjectId,
    Guid MilestoneId,
    string TaskCode,
    string Title,
    string Status,
    int CompletionPct,
    Guid? AssignedToUserId);
