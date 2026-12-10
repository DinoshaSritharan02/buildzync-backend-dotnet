namespace BuildZync.Domain.Modules.DecisionsVariations;

/// <summary>Itemised BOQ change line (DB v3.2 T77).</summary>
public sealed record VariationLineItem(
    Guid Id,
    Guid VariationId,
    string LineCode,
    string ItemDescription,
    decimal Qty,
    string Unit,
    decimal UnitRateMinorUnits,
    long AmountMinorUnits,
    DateTimeOffset CreatedAt);
