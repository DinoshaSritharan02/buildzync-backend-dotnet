namespace BuildZync.Domain.Modules.Procurement;

/// <summary>DB v3.2 T28 <c>material_requests.status</c>.</summary>
public enum MaterialRequestStatus
{
    PendingPM = 0,
    ApprovedForQuote = 1,
    Ordered = 2,
    Fulfilled = 3,
    Rejected = 4
}
