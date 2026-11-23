namespace BuildZync.Domain.Modules.Procurement;

/// <summary>DB v3.2 T31 <c>external_purchase_orders.status</c>.</summary>
public enum PurchaseOrderStatus
{
    IssuedExternal = 0,
    PartiallyDelivered = 1,
    Delivered = 2,
    Closed = 3
}
