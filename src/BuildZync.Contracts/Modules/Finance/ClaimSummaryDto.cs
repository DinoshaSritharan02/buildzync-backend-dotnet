using BuildZync.Contracts.Common;

namespace BuildZync.Contracts.Modules.Finance;

/// <summary>
/// Claim summary (M6-08). External remittance proof ≠ PM bank verification (M6-09).
/// </summary>
public sealed record ClaimSummaryDto(
    Guid ClaimId,
    Guid ProjectId,
    string Status,
    MoneyAmountDto BaseAmount,
    MoneyAmountDto VariationAmount,
    MoneyAmountDto UnforeseenAmount);
