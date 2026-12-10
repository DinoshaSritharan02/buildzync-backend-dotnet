using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Procurement;

namespace BuildZync.Application.Abstractions;

/// <summary>Procurement store port for Active Project HTTP (synthetic fixture or later persistence).</summary>
public interface IProcurementWorkspace
{
    Task<IReadOnlyList<MaterialRequestBehavior>> ListRequestsAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    Task<MaterialRequestBehavior?> GetRequestAsync(
        Guid projectId,
        Guid materialRequestId,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    void SaveRequest(MaterialRequestBehavior request);

    Task<IReadOnlyList<ExternalVendorBehavior>> ListVendorsAsync(
        Guid organisationId,
        CancellationToken cancellationToken = default);

    Task<ExternalVendorBehavior?> GetVendorAsync(
        Guid vendorId,
        CancellationToken cancellationToken = default);

    void SaveVendor(ExternalVendorBehavior vendor);

    Task<IReadOnlyList<ExternalPurchaseOrderBehavior>> ListPurchaseOrdersAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    Task<ExternalPurchaseOrderBehavior?> GetPurchaseOrderAsync(
        Guid projectId,
        Guid purchaseOrderId,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchaseOrderLineBehavior>> ListPoLinesAsync(
        Guid purchaseOrderId,
        CancellationToken cancellationToken = default);

    void SavePurchaseOrder(
        ExternalPurchaseOrderBehavior po,
        IReadOnlyList<PurchaseOrderLineBehavior> lines,
        MaterialRequestBehavior linkedRequest);

    Task<IReadOnlyList<MaterialReceiptBehavior>> ListReceiptsAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    Task<MaterialReceiptBehavior?> GetReceiptAsync(
        Guid projectId,
        Guid receiptId,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    void SaveReceipt(
        MaterialReceiptBehavior receipt,
        ExternalPurchaseOrderBehavior? updatedPo = null);
}
