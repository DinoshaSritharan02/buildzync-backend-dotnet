namespace BuildZync.Domain.Modules.DecisionsVariations;

/// <summary>DB v3.2 T40 <c>variation_requests.status</c>.</summary>
public enum VariationStatus
{
    Draft = 0,
    PendingReview = 1,
    Approved = 2,
    Rejected = 3,
    Cancelled = 4
}
