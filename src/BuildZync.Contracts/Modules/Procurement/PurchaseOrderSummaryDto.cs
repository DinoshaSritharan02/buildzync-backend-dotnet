namespace BuildZync.Contracts.Modules.Procurement;

/// <summary>External PO summary. Vendor is a directory record only (no supplier login).</summary>
public sealed record PurchaseOrderSummaryDto(
    Guid PurchaseOrderId,
    Guid ProjectId,
    Guid MaterialRequestId,
    Guid VendorId,
    string PoNumber,
    long TotalAmountMinorUnits,
    string Status,
    DateOnly ExpectedDeliveryDate,
    long RowVersion);
