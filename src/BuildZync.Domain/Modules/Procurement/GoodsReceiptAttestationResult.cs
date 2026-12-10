namespace BuildZync.Domain.Modules.Procurement;

public sealed record GoodsReceiptAttestationResult(
    MaterialReceiptBehavior Receipt,
    IReadOnlyList<QuantityException> Exceptions,
    PurchaseOrderStatus SuggestedPoStatus,
    bool HasQuantityException);
