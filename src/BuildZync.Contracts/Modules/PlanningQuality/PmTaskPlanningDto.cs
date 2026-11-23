namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>PM planning projection — may include firm-private cost fields (M4-04).</summary>
public sealed record PmTaskPlanningDto(
    Guid TaskId,
    Guid ProjectId,
    Guid MilestoneId,
    string TaskCode,
    string Title,
    string Status,
    int CompletionPct,
    bool PublishedToOwner,
    Guid? AssignedToUserId,
    long? InternalLabourRateMinorUnits,
    long? InternalCostMinorUnits,
    long? WageTotalMinorUnits);
