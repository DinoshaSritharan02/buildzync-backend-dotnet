namespace BuildZync.Domain.Modules.FieldOperations;

public static class FieldOperationsErrorCode
{
    public const string ActorNotInScope = "FIELD_ACTOR_NOT_IN_SCOPE";
    public const string InvalidReportState = "FIELD_INVALID_REPORT_STATE";
    public const string ValidationFailed = "FIELD_VALIDATION_FAILED";
    public const string DuplicateAttendance = "FIELD_DUPLICATE_ATTENDANCE";
    public const string WorkerSelfServiceDenied = "FIELD_WORKER_SELF_SERVICE_DENIED";
    public const string HeadcountMismatch = "FIELD_HEADCOUNT_MISMATCH";
    public const string StaleReportVersion = "FIELD_STALE_REPORT_VERSION";
    public const string ReturnReasonRequired = "FIELD_RETURN_REASON_REQUIRED";
    public const string ReviewedNotPublished = "FIELD_REVIEWED_NOT_PUBLISHED";
}
