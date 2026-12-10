namespace BuildZync.Domain.Modules.Procurement;

public class MaterialReceiptLine
{
    public required string Id { get; set; }

    public required string ReceiptId { get; set; }

    public required string PurchaseOrderLineId { get; set; }

    public decimal ArrivedQty { get; set; }

    public decimal AcceptedQty { get; set; }

    public decimal RejectedQty { get; set; }

    public decimal DamagedQty { get; set; }

    public string? Notes { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
