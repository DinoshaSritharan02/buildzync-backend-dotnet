namespace BuildZync.Domain.Modules.HandoverReviews;

/// <summary>DB v3.2 T78 <c>handover_events.event_type</c>.</summary>
public enum HandoverEventType
{
    Submitted = 0,
    Returned = 1,
    Resubmitted = 2,
    OwnerAcknowledged = 3,
    Completed = 4
}
