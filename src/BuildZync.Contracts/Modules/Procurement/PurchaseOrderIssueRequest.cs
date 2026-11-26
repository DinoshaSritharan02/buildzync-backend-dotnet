namespace BuildZync.Contracts.Modules.Procurement;

/// <summary>PM issues an external purchase order for an ApprovedForQuote material request.</summary>
public sealed record PurchaseOrderIssueRequest(
    Guid MaterialRequestId,
    Guid VendorId,
    string PoNumber,
    long TotalAmountMinorUnits,
    DateOnly ExpectedDeliveryDate);
