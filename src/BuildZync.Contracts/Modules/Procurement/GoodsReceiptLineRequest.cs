namespace BuildZync.Contracts.Modules.Procurement;

/// <summary>One physical GRN line attested by Supervisor.</summary>
public sealed record GoodsReceiptLineRequest(
    Guid PurchaseOrderLineId,
    decimal ArrivedQty,
    decimal AcceptedQty,
    decimal RejectedQty,
    decimal DamagedQty,
    string? Notes = null);
