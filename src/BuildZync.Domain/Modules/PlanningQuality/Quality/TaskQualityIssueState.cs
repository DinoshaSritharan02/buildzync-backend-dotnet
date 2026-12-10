namespace BuildZync.Domain.Modules.PlanningQuality.Quality;

/// <summary>Task-linked quality issue state (M5-05). Always bound to <see cref="TaskId"/>.</summary>
public sealed record TaskQualityIssueState(
    Guid TaskId,
    Guid ProjectId,
    Guid MilestoneId,
    bool PublishedToOwner,
    bool OwnerAccepted,
    OwnerIssueStatus IssueStatus,
    int RoundNo,
    Guid? RectificationTaskId,
    bool RectificationEvidenceRepublished,
    DateTimeOffset? FlaggedAt,
    string? LatestIssueNote)
{
    public static TaskQualityIssueState Healthy(
        Guid taskId,
        Guid projectId,
        Guid milestoneId,
        bool publishedToOwner = true,
        bool ownerAccepted = false) =>
        new(
            taskId,
            projectId,
            milestoneId,
            publishedToOwner,
            ownerAccepted,
            OwnerIssueStatus.None,
            RoundNo: 0,
            RectificationTaskId: null,
            RectificationEvidenceRepublished: false,
            FlaggedAt: null,
            LatestIssueNote: null);

    public bool IsOpen =>
        IssueStatus is OwnerIssueStatus.Flagged or OwnerIssueStatus.Rectifying;
}
