namespace BuildZync.Contracts.Modules.Finance;

/// <summary>
/// Register path payment-events/sent body; claimId required (no project-level invent).
/// </summary>
public sealed record PaymentEventSentRequest(
    Guid ClaimId,
    string PaymentRef,
    string PaymentMethod,
    string BankName,
    long AmountPaidMinorUnits,
    DateOnly PaymentDate,
    string? SlipObjectKey = null);
