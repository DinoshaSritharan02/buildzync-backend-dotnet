namespace BuildZync.Contracts.Modules.Finance;

/// <summary>Verified remittance allocation against a claim (records only).</summary>
public sealed record PaymentAllocationDto(
    Guid AllocationId,
    Guid PaymentEventId,
    Guid ClaimId,
    long AllocatedAmountMinorUnits,
    Guid AllocatedByUserId,
    DateTimeOffset CreatedAtUtc);
