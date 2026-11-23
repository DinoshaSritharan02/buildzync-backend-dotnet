namespace BuildZync.Domain.Modules.DecisionsVariations;

public sealed record VariationBaselineApplyResult(
    VariationRequest Variation,
    ContractAdjustmentEntry Adjustment,
    long PreviousContractValueMinorUnits,
    long NewContractValueMinorUnits);
