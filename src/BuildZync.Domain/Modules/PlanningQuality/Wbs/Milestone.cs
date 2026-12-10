namespace BuildZync.Domain.Modules.PlanningQuality.Wbs;

/// <summary>
/// Commercial / progress milestone under a work package (DB v3.2 T18 <c>milestones</c>).
/// Maps to floor / phase gates within a WBS block.
/// </summary>
public sealed record Milestone(
    Guid Id,
    Guid ProjectId,
    Guid WorkPackageId,
    string Title,
    int SequenceOrder);
