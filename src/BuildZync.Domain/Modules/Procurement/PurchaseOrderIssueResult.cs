namespace BuildZync.Domain.Modules.Procurement;

public sealed record PurchaseOrderIssueResult(
    ExternalPurchaseOrderBehavior PurchaseOrder,
    MaterialRequestBehavior MaterialRequest);
