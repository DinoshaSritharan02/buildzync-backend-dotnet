namespace BuildZync.Domain.Modules.Procurement;

/// <summary>
/// In-memory Dev2 receipt-line contract. Not an EF entity.
/// Canonical persistence remains <see cref="MaterialReceiptLine"/>.
/// </summary>
public sealed record MaterialReceiptLineBehavior(
    Guid Id,
    Guid PurchaseOrderLineId,
    decimal ArrivedQty,
    decimal AcceptedQty,
    decimal RejectedQty,
    decimal DamagedQty,
    string? Notes = null);
