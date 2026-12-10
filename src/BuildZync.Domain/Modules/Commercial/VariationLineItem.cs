namespace BuildZync.Domain.Modules.Commercial;

public class VariationLineItem
{
    public required string Id { get; set; }

    public required string VariationId { get; set; }

    public required string LineCode { get; set; }

    public required string ItemDescription { get; set; }

    public decimal Qty { get; set; }

    public required string Unit { get; set; }

    public decimal UnitRateMinorUnits { get; set; }

    public long AmountMinorUnits { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
