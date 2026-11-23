namespace BuildZync.Domain.Modules.HandoverReviews;

public static class HandoverErrorCode
{
    public const string ValidationFailed = "HND_VALIDATION_FAILED";
    public const string ActorNotInScope = "HND_ACTOR_NOT_IN_SCOPE";
    public const string InvalidState = "HND_INVALID_STATE";
    public const string UploadNotPublish = "HND_UPLOAD_NOT_PUBLISH";
    public const string ChecklistIncomplete = "HND_CHECKLIST_INCOMPLETE";
    public const string ReturnReasonRequired = "HND_RETURN_REASON_REQUIRED";
    public const string PublicUrlForbidden = "HND_PUBLIC_URL_FORBIDDEN";
    public const string PrivateDocumentDenied = "HND_PRIVATE_DOCUMENT_DENIED";
    public const string PrematureComplete = "HND_PREMATURE_COMPLETE";
    public const string MilestonesNotAccepted = "HND_MILESTONES_NOT_ACCEPTED";
    public const string OpenIssuesRemain = "HND_OPEN_ISSUES_REMAIN";
    public const string FinanceNotCleared = "HND_FINANCE_NOT_CLEARED";
    public const string FinalRevisionImmutable = "HND_FINAL_REVISION_IMMUTABLE";
}
