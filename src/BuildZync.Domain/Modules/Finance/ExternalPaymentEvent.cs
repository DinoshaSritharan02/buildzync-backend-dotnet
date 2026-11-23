namespace BuildZync.Domain.Modules.Finance;

/// <summary>Immutable external payment event (DB v3.2 T74). Platform transfers no funds.</summary>
public sealed record ExternalPaymentEvent(
    Guid Id,
    Guid ProjectId,
    Guid? ClaimId,
    Guid? PaymentRecordId,
    Guid ActorUserId,
    string ActorRole,
    ExternalPaymentEventType EventType,
    long AmountMinorUnits,
    DateTimeOffset OccurredAt);
