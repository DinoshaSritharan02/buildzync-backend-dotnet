namespace BuildZync.Contracts.Modules.Finance;

/// <summary>Immutable external payment event projection (records only).</summary>
public sealed record ExternalPaymentEventDto(
    Guid EventId,
    Guid ProjectId,
    Guid? ClaimId,
    Guid? PaymentRecordId,
    string EventType,
    long AmountMinorUnits,
    DateTimeOffset OccurredAtUtc);
