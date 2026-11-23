namespace BuildZync.Domain.Modules.Procurement;

public sealed record QuantityException(
    Guid PurchaseOrderLineId,
    string ItemCode,
    QuantityExceptionKind Kind,
    decimal OrderedQty,
    decimal ArrivedQty,
    decimal AcceptedQty,
    decimal RejectedQty,
    decimal DamagedQty,
    decimal StockAdjustmentQty);
