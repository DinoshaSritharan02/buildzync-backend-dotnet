namespace BuildZync.Contracts.Modules.DecisionsVariations;

/// <summary>Itemised material/labour lines backing a variation valuation.</summary>
public sealed record VariationBreakdownDto(
    Guid VariationId,
    Guid ProjectId,
    string RequestCode,
    long CostImpactMinorUnits,
    int TimeImpactDays,
    IReadOnlyList<VariationBreakdownLineDto> Lines);
