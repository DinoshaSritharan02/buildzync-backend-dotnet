namespace BuildZync.Contracts.Modules.Finance;

/// <summary>
/// Register path payment-events/received body; claimId required (no project-level invent).
/// </summary>
public sealed record PaymentEventReceivedRequest(
    Guid ClaimId,
    Guid PaymentRecordId,
    long ReceivedAmountMinorUnits,
    string? Notes = null);
