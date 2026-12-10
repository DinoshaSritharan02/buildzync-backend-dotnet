namespace BuildZync.Domain.Modules.Procurement;

/// <summary>
/// In-memory Dev2 PO lifecycle contract. Not an EF entity and not mapped to external_purchase_orders.
/// Canonical persistence remains <see cref="ExternalPurchaseOrder"/>.
/// </summary>
public sealed record ExternalPurchaseOrderBehavior(
    Guid Id,
    Guid ProjectId,
    Guid OrganisationId,
    Guid VendorId,
    string PoNumber,
    Guid MaterialRequestId,
    long TotalAmountMinorUnits,
    PurchaseOrderStatus Status,
    DateOnly ExpectedDeliveryDate,
    Guid IssuedByUserId,
    DateTimeOffset IssuedAt,
    long RowVersion = 1);
