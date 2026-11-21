namespace BuildZync.Application.Features.PlanningQuality;

/// <summary>
/// Internal planning source row (not a wire DTO). Contains firm-private commercial fields
/// that role projections must strip for Supervisor / Owner / Admin.
/// </summary>
public sealed record TaskPlanningSource(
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
    long? WageTotalMinorUnits,
    long? MarginMinorUnits);
