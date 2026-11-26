using BuildZync.Contracts.Common;

namespace BuildZync.Contracts.Modules.Finance;

/// <summary>
/// Owner finance summary — baseline contract + unique adjustments + claim rollups.
/// </summary>
public sealed record OwnerFinanceSummaryDto(
    Guid ProjectId,
    MoneyAmountDto? BaselineContractValue,
    long AdjustmentTotalMinorUnits,
    long ClaimTotalMinorUnits,
    int ClaimCount,
    int AdjustmentCount);
