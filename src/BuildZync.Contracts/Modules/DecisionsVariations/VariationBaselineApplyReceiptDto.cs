using BuildZync.Contracts.Common;

namespace BuildZync.Contracts.Modules.DecisionsVariations;

/// <summary>Once-only baseline apply receipt (M6-12).</summary>
public sealed record VariationBaselineApplyReceiptDto(
    Guid VariationId,
    Guid ProjectId,
    Guid AdjustmentId,
    string Status,
    MoneyAmountDto PreviousContractValue,
    MoneyAmountDto NewContractValue,
    long RowVersion);
