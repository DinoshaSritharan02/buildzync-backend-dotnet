namespace BuildZync.Contracts.Modules.DecisionsVariations;

/// <summary>One BOQ change line on a variation breakdown.</summary>
public sealed record VariationBreakdownLineDto(
    Guid LineId,
    string LineCode,
    string ItemDescription,
    decimal Qty,
    string Unit,
    decimal UnitRateMinorUnits,
    long AmountMinorUnits);
