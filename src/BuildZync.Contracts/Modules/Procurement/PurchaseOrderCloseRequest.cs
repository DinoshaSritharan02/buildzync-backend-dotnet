namespace BuildZync.Contracts.Modules.Procurement;

/// <summary>PM closes a delivered/partial PO and fulfills the linked material request.</summary>
public sealed record PurchaseOrderCloseRequest(long ExpectedRowVersion);
