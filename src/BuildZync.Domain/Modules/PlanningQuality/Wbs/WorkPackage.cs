namespace BuildZync.Domain.Modules.PlanningQuality.Wbs;

/// <summary>
/// Major WBS phase / block grouping milestones (DB v3.2 T17 <c>work_packages</c>).
/// Auth-independent domain node — no persistence or actor checks.
/// </summary>
public sealed record WorkPackage(
    Guid Id,
    Guid ProjectId,
    string Code,
    string Title,
    int DisplayOrder);
