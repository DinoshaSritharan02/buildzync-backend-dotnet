namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>Provisional WBS summary DTO (M4) — not a frozen OpenAPI schema.</summary>
public sealed record WorkPackageSummaryDto(
    Guid WorkPackageId,
    Guid ProjectId,
    string Title,
    int SortOrder);
