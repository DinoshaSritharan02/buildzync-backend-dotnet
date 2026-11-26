namespace BuildZync.Contracts.Modules.Procurement;

/// <summary>PO detail with lines for Supervisor GRN attestation.</summary>
public sealed record PurchaseOrderDetailDto(
    Guid PurchaseOrderId,
    Guid ProjectId,
    Guid MaterialRequestId,
    Guid VendorId,
    string PoNumber,
    long TotalAmountMinorUnits,
    string Status,
    DateOnly ExpectedDeliveryDate,
    long RowVersion,
    IReadOnlyList<PurchaseOrderLineDto> Lines);

/// <summary>PO line quantities for GRN matching.</summary>
public sealed record PurchaseOrderLineDto(
    Guid PurchaseOrderLineId,
    string ItemCode,
    string ItemDescription,
    string Unit,
    decimal OrderedQty);
