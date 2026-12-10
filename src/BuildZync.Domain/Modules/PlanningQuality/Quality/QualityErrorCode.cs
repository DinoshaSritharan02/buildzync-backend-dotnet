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

    // M6-15 — task / evidence / notification reference guards
    public const string TaskNotFound = "QUALITY_TASK_NOT_FOUND";
    public const string CrossProjectTaskDenied = "QUALITY_CROSS_PROJECT_TASK_DENIED";
    public const string CrossProjectEvidenceDenied = "QUALITY_CROSS_PROJECT_EVIDENCE_DENIED";
    public const string EvidenceTaskMismatch = "QUALITY_EVIDENCE_TASK_MISMATCH";
    public const string UnpublishedEvidenceDenied = "QUALITY_UNPUBLISHED_EVIDENCE_DENIED";
    public const string EvidenceRequired = "QUALITY_EVIDENCE_REQUIRED";
    public const string StaleIssueRevision = "QUALITY_STALE_ISSUE_REVISION";
    public const string ObjectKeyDisclosureDenied = "QUALITY_OBJECT_KEY_DISCLOSURE_DENIED";
    public const string NotificationNotEligible = "QUALITY_NOTIFICATION_NOT_ELIGIBLE";
    public const string AiAutoAcceptDenied = "QUALITY_AI_AUTO_ACCEPT_DENIED";
}
