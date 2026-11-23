namespace BuildZync.Domain.Modules.PlanningQuality.Quality;

/// <summary>
/// Milestone quality sign-off is separate from task Flag Issue resolution (M5-05).
/// Open issues block milestone accept; milestone accept never closes issues.
/// </summary>
public static class MilestoneSignOffSeparation
{
    public static QualityResult<object> EnsureCanSignOffMilestone(
        Guid milestoneId,
        IReadOnlyList<TaskQualityIssueState> tasksInMilestone)
    {
        var open = tasksInMilestone
            .Where(t => t.MilestoneId == milestoneId && t.IsOpen)
            .Select(t => t.TaskId)
            .ToList();

        if (open.Count > 0)
        {
            return QualityResult<object>.Fail(
                QualityErrorCode.MilestoneSignOffSeparate,
                $"Milestone '{milestoneId}' cannot be signed off while open task issues remain: {string.Join(", ", open)}.");
        }

        var unaccepted = tasksInMilestone
            .Where(t => t.MilestoneId == milestoneId && !t.OwnerAccepted)
            .Select(t => t.TaskId)
            .ToList();

        if (unaccepted.Count > 0)
        {
            return QualityResult<object>.Fail(
                QualityErrorCode.MilestoneSignOffSeparate,
                $"Milestone '{milestoneId}' sign-off requires Owner acceptance on all tasks; pending: {string.Join(", ", unaccepted)}.");
        }

        return QualityResult<object>.Ok(new object());
    }
}
