namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>
/// Admin metadata-only planning summary (M4-04).
/// Rejects wages/rates/costs — counts and lifecycle labels only.
/// </summary>
public sealed record AdminTaskPlanningMetadataDto(
    Guid ProjectId,
    int TaskCount,
    int PublishedTaskCount,
    string LifecycleStatus);
