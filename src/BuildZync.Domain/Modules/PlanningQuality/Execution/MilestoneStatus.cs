namespace BuildZync.Domain.Modules.PlanningQuality.Execution;

/// <summary>DB v3.2 T18 <c>milestones.status</c>.</summary>
public enum MilestoneStatus
{
    NotStarted = 0,
    InProgress = 1,
    UnderReview = 2,
    CompletedAccepted = 3,
    Delayed = 4
}
