namespace BuildZync.Domain.Modules.AdminGovernance;

/// <summary>
/// Company verification case status (M7-03 companion).
/// Never inferred from / into account suspension (QA-STATE-01).
/// </summary>
public enum CompanyVerificationStatus
{
    NotSubmitted = 0,
    PendingReview = 1,
    NeedsInformation = 2,
    Verified = 3,
    Rejected = 4,
    Revoked = 5,
    Expired = 6,
    AppealPending = 7
}
