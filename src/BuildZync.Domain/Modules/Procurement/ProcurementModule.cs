namespace BuildZync.Domain.Modules.Procurement;

/// <summary>
/// Material requests, external POs and Supervisor-attested GRN (M6).
/// M6-01: <see cref="MaterialRequestService"/> / <see cref="PurchaseOrderService"/> —
/// suppliers are external records only (no login/portal).
/// M6-02: <see cref="GoodsReceiptService"/> — Supervisor-attested GRN; over/short/damaged exceptions.
/// </summary>
public static class ProcurementModule
{
    public const string Name = "Procurement";
    public const string OwnerDeveloper = "Dev2";
}
