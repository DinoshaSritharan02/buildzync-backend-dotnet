namespace BuildZync.Domain.Modules.Finance;

/// <summary>
/// Owner bank-slip remittance proof (DB v3.2 T34).
/// Proof ≠ receipt — PendingPm until PM attests received funds.
/// </summary>
public sealed record ExternalPaymentRecord(
    Guid Id,
    Guid ClaimId,
    Guid ProjectId,
    string PaymentRef,
    PaymentMethod PaymentMethod,
    string BankName,
    long AmountPaidMinorUnits,
    DateOnly PaymentDate,
    string? SlipObjectKey,
    Guid? SlipFileAssetId,
    PmVerificationStatus PmVerificationStatus,
    Guid? VerifiedByPmUserId,
    DateTimeOffset? VerifiedAt,
    long? ReceivedAmountMinorUnits,
    DateTimeOffset? ReconciledAt,
    string? Notes,
    DateTimeOffset CreatedAt);
