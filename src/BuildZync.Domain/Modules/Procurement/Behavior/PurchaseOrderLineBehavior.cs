namespace BuildZync.Domain.Modules.Procurement;

/// <summary>
/// In-memory Dev2 PO-line contract used by GRN quantity checks. Not an EF entity.
/// Canonical persistence remains <see cref="PurchaseOrderLine"/>.
/// </summary>
public sealed record PurchaseOrderLineBehavior(
    Guid Id,
    Guid PurchaseOrderId,
    string ItemCode,
    string ItemDescription,
    string Unit,
    decimal OrderedQty);
