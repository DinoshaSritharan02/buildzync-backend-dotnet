namespace BuildZync.Domain.Modules.PlanningQuality.Execution;

/// <summary>Auth-independent allowed transitions for <see cref="MilestoneStatus"/>.</summary>
public static class MilestoneStateMachine
{
    private static readonly HashSet<(MilestoneStatus From, MilestoneStatus To)> Allowed =
    [
        (MilestoneStatus.NotStarted, MilestoneStatus.InProgress),
        (MilestoneStatus.NotStarted, MilestoneStatus.Delayed),
        (MilestoneStatus.InProgress, MilestoneStatus.UnderReview),
        (MilestoneStatus.InProgress, MilestoneStatus.Delayed),
        (MilestoneStatus.UnderReview, MilestoneStatus.CompletedAccepted),
        (MilestoneStatus.UnderReview, MilestoneStatus.InProgress), // rejected / returned
        (MilestoneStatus.UnderReview, MilestoneStatus.Delayed),
        (MilestoneStatus.Delayed, MilestoneStatus.InProgress),
        (MilestoneStatus.Delayed, MilestoneStatus.UnderReview)
    ];

    public static bool CanTransition(MilestoneStatus from, MilestoneStatus to) =>
        from == to || Allowed.Contains((from, to));

    public static ExecutionResult<MilestoneStatus> EnsureTransition(MilestoneStatus from, MilestoneStatus to)
    {
        if (CanTransition(from, to))
            return ExecutionResult<MilestoneStatus>.Ok(to);

        return ExecutionResult<MilestoneStatus>.Fail(
            ExecutionErrorCode.InvalidTransition,
            $"Milestone transition {from} → {to} is not allowed.");
    }
}
