namespace BuildZync.Contracts.Modules.Finance;

/// <summary>Contractor project payment-events composite (proofs + allocations + events).</summary>
public sealed record ProjectPaymentEventsDto(
    IReadOnlyList<PaymentProofSummaryDto> Proofs,
    IReadOnlyList<PaymentAllocationDto> Allocations,
    IReadOnlyList<ExternalPaymentEventDto> Events);
