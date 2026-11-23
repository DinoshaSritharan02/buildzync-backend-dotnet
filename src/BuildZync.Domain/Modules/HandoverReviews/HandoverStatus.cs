namespace BuildZync.Domain.Modules.HandoverReviews;

/// <summary>DB v3.2 T41 <c>digital_handovers.status</c>.</summary>
public enum HandoverStatus
{
    Draft = 0,
    SubmittedToOwner = 1,
    ReturnedForRectification = 2,
    AcceptedCompleted = 3
}
