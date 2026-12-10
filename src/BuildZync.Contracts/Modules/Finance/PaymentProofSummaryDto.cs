using BuildZync.Contracts.Common;

namespace BuildZync.Contracts.Modules.Finance;

/// <summary>
/// Remittance proof summary (M6-09). Proof ≠ PM receipt; ObjectKey never exposed on Owner DTO.
/// </summary>
public sealed record PaymentProofSummaryDto(
    Guid PaymentRecordId,
    Guid ClaimId,
    Guid ProjectId,
    string PaymentRef,
    string PaymentMethod,
    string BankName,
    MoneyAmountDto AmountPaid,
    MoneyAmountDto? AmountReceived,
    string PmVerificationStatus,
    DateOnly PaymentDate,
    DateTimeOffset? VerifiedAt,
    DateTimeOffset? ReconciledAt);
