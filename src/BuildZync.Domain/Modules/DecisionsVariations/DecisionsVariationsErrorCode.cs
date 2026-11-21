namespace BuildZync.Domain.Modules.DecisionsVariations;

public static class DecisionsVariationsErrorCode
{
    public const string ValidationFailed = "VAR_VALIDATION_FAILED";
    public const string ActorNotInScope = "VAR_ACTOR_NOT_IN_SCOPE";
    public const string InvalidState = "VAR_INVALID_STATE";
    public const string StaleVersion = "VAR_STALE_VERSION";
    public const string UnauthorizedApproval = "VAR_UNAUTHORIZED_APPROVAL";
    public const string DuplicateBaselinePost = "VAR_DUPLICATE_BASELINE_POST";
    public const string RejectionReasonRequired = "VAR_REJECTION_REASON_REQUIRED";
}
