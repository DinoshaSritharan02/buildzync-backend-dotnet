namespace BuildZync.Domain.Modules.Procurement;

public class PurchaseOrderLine
{
    public required string Id { get; set; }

    public required string PurchaseOrderId { get; set; }

    public string? MaterialRequestId { get; set; }

    public required string ItemCode { get; set; }

    public required string ItemDescription { get; set; }

    public required string Unit { get; set; }

    public decimal OrderedQty { get; set; }

    public decimal UnitRateMinorUnits { get; set; }

    public long LineAmountMinorUnits { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
