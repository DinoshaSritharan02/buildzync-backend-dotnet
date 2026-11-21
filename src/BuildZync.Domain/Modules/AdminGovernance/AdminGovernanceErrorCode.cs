namespace BuildZync.Domain.Modules.AdminGovernance;

public static class AdminGovernanceErrorCode
{
    public const string ActorNotInScope = "ADM_ACTOR_NOT_IN_SCOPE";
    public const string MfaRequired = "ADM_MFA_REQUIRED";
    public const string ValidationFailed = "ADM_VALIDATION_FAILED";
    public const string CommercialFieldDenied = "ADM_COMMERCIAL_FIELD_DENIED";
    public const string PageSizeExceeded = "ADM_PAGE_SIZE_EXCEEDED";
    public const string InvalidState = "ADM_INVALID_STATE";
    public const string PayloadImmutable = "ADM_PAYLOAD_IMMUTABLE";
    public const string AuditImmutable = "ADM_AUDIT_IMMUTABLE";
    public const string DuplicateDelivery = "ADM_DUPLICATE_DELIVERY";
    public const string ModerationReasonRequired = "ADM_MODERATION_REASON_REQUIRED";
    public const string StaleVersion = "ADM_STALE_VERSION";
    public const string UnauthorizedWrite = "ADM_UNAUTHORIZED_WRITE";
    public const string PrivilegeEscalationDenied = "ADM_PRIVILEGE_ESCALATION_DENIED";
    public const string FeatureGated = "ADM_FEATURE_GATED";
    public const string InvalidTarget = "ADM_INVALID_TARGET";
    public const string SelfRestrictionDenied = "ADM_SELF_RESTRICTION_DENIED";
    public const string ReasonRequired = "ADM_REASON_REQUIRED";
    public const string ActorSuspended = "ADM_ACTOR_SUSPENDED";
}
