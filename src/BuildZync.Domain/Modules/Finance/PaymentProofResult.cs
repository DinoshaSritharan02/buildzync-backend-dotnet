namespace BuildZync.Domain.Modules.Finance;

/// <summary>Outcome of Owner proof submit or PM verification/reconcile steps.</summary>
public sealed record PaymentProofResult(
    ExternalPaymentRecord Record,
    ExternalPaymentEvent Event,
    MilestoneClaim Claim,
    PaymentAllocation? Allocation = null);
