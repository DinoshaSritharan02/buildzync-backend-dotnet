namespace BuildZync.Domain.Modules.PlanningQuality.Quality;

public static class QualityErrorCode
{
    public const string ActorNotInScope = "QUALITY_ACTOR_NOT_IN_SCOPE";
    public const string TaskNotPublished = "QUALITY_TASK_NOT_PUBLISHED";
    public const string InvalidIssueState = "QUALITY_INVALID_ISSUE_STATE";
    public const string NoteRequired = "QUALITY_NOTE_REQUIRED";
    public const string StandaloneSnagDenied = "QUALITY_STANDALONE_SNAG_DENIED";
    public const string CloseRequiresOwnerPath = "QUALITY_CLOSE_REQUIRES_OWNER";
    public const string MilestoneSignOffSeparate = "QUALITY_MILESTONE_SIGNOFF_SEPARATE";
}
