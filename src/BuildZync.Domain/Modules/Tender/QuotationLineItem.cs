namespace BuildZync.Domain.Modules.Tender;

public class QuotationLineItem
{
    public required string Id { get; set; }

    public required string QuotationId { get; set; }

    public required string ItemCode { get; set; }

    public required string Description { get; set; }

    public required string Unit { get; set; }

    public decimal Quantity { get; set; }

    public long? RateMinorUnits { get; set; }

    public long? AmountMinorUnits { get; set; }

    public bool IsOptional { get; set; } = false;

    public int SortOrder { get; set; } = 0;
}
