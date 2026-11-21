namespace BuildZync.Domain.Modules.Finance;

/// <summary>DB v3.2 T74 <c>external_payment_events.event_type</c>.</summary>
public enum ExternalPaymentEventType
{
    OwnerSent = 0,
    ContractorReceived = 1,
    Verified = 2,
    Disputed = 3,
    Reconciled = 4,
    Reversed = 5
}
