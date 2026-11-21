namespace BuildZync.Domain.Modules.Finance;

/// <summary>Allocation of a verified receipt event against a claim (DB v3.2 T75).</summary>
public sealed record PaymentAllocation(
    Guid Id,
    Guid PaymentEventId,
    Guid ClaimId,
    long AllocatedAmountMinorUnits,
    Guid AllocatedByUserId,
    DateTimeOffset CreatedAt);
