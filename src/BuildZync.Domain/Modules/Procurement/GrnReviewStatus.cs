namespace BuildZync.Domain.Modules.Procurement;

/// <summary>DB v3.2 T32 <c>material_receipts.review_status</c> — PM review ≠ Supervisor attestation.</summary>
public enum GrnReviewStatus
{
    Submitted = 0,
    UnderReview = 1,
    ExceptionPending = 2,
    Resolved = 3
}
