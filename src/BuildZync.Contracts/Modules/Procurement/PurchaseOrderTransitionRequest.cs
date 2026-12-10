namespace BuildZync.Contracts.Modules.Procurement;

/// <summary>PM transitions an external PO (Issued → Delivered path, etc.).</summary>
public sealed record PurchaseOrderTransitionRequest(
    string TargetStatus,
    long ExpectedRowVersion);
