namespace BuildZync.Domain.Modules.Procurement;

public class VendorInvoiceRecord
{
    public required string Id { get; set; }

    public required string OrgId { get; set; }

    public required string ProjectId { get; set; }

    public string? PurchaseOrderId { get; set; }

    public required string VendorId { get; set; }

    public required string InvoiceNumber { get; set; }

    public long InvoiceAmountMinorUnits { get; set; }

    public DateOnly InvoiceDate { get; set; }

    public string? FileAssetId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
