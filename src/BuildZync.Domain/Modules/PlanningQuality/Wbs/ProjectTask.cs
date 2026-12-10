namespace BuildZync.Domain.Modules.PlanningQuality.Wbs;

/// <summary>
/// Leaf execution task under milestone + work package (DB v3.2 T20 <c>project_tasks</c>).
/// </summary>
public sealed record ProjectTask(
    Guid Id,
    Guid ProjectId,
    Guid WorkPackageId,
    Guid MilestoneId,
    string TaskCode,
    string Title);
