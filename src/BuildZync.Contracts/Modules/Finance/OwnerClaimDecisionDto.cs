using BuildZync.Contracts.Common;

namespace BuildZync.Contracts.Modules.Finance;

/// <summary>
/// Owner-visible claim decision projection (M6-08).
/// No contractor-private cost/wage fields; remittance proof handled separately (M6-09).
/// </summary>
public sealed record OwnerClaimDecisionDto(
    Guid ClaimId,
    Guid ProjectId,
    string ClaimNumber,
    string Status,
    MoneyAmountDto TotalClaimed,
    DateTimeOffset? SubmittedAt,
    DateTimeOffset? DecidedAt,
    string? RejectionReason,
    int ClaimVersion);
