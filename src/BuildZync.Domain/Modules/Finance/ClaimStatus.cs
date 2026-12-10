namespace BuildZync.Domain.Modules.Finance;

/// <summary>
/// DB v3.2 T33 claim status. App never moves money — record decisions only.
/// </summary>
public enum ClaimStatus
{
    Draft = 0,
    Submitted = 1,
    OwnerReview = 2,
    Approved = 3,
    Rejected = 4,
    Cancelled = 5,
    PartiallyPaid = 6,
    Sent = 7,
    PartiallyReconciled = 8,
    Reconciled = 9,
    Disputed = 10
}
