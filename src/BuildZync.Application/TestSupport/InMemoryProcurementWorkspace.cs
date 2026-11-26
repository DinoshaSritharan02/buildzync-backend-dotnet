using System.Collections.Concurrent;
using BuildZync.Application.Abstractions;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Procurement;

namespace BuildZync.Application.TestSupport;

/// <summary>Process-local procurement workspace for synthetic HTTP tests.</summary>
public sealed class InMemoryProcurementWorkspace : IProcurementWorkspace
{
    private readonly ConcurrentDictionary<Guid, MaterialRequestBehavior> _requests;
    private readonly ConcurrentDictionary<Guid, ExternalVendorBehavior> _vendors;
    private readonly ConcurrentDictionary<Guid, ExternalPurchaseOrderBehavior> _pos;
    private readonly ConcurrentDictionary<Guid, List<PurchaseOrderLineBehavior>> _poLines;
    private readonly ConcurrentDictionary<Guid, MaterialReceiptBehavior> _receipts;

    public InMemoryProcurementWorkspace()
    {
        _requests = new ConcurrentDictionary<Guid, MaterialRequestBehavior>(
            SyntheticProcurementFixture.SeedRequests.ToDictionary(r => r.Id));
        _vendors = new ConcurrentDictionary<Guid, ExternalVendorBehavior>(
            SyntheticProcurementFixture.SeedVendors.ToDictionary(v => v.Id));
        _pos = new ConcurrentDictionary<Guid, ExternalPurchaseOrderBehavior>(
            new Dictionary<Guid, ExternalPurchaseOrderBehavior>
            {
                [SyntheticProcurementFixture.IssuedPoId] = SyntheticProcurementFixture.SeedIssuedPo
            });
        _poLines = new ConcurrentDictionary<Guid, List<PurchaseOrderLineBehavior>>(
            new Dictionary<Guid, List<PurchaseOrderLineBehavior>>
            {
                [SyntheticProcurementFixture.IssuedPoId] =
                    SyntheticProcurementFixture.SeedPoLines.ToList()
            });
        _receipts = new ConcurrentDictionary<Guid, MaterialReceiptBehavior>();
    }

    public Task<IReadOnlyList<MaterialRequestBehavior>> ListRequestsAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<IReadOnlyList<MaterialRequestBehavior>>([]);

        IReadOnlyList<MaterialRequestBehavior> list = _requests.Values
            .Where(r => r.ProjectId == projectId)
            .OrderBy(r => r.CreatedAt)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<MaterialRequestBehavior?> GetRequestAsync(
        Guid projectId,
        Guid materialRequestId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<MaterialRequestBehavior?>(null);

        if (!_requests.TryGetValue(materialRequestId, out var request) || request.ProjectId != projectId)
            return Task.FromResult<MaterialRequestBehavior?>(null);

        return Task.FromResult<MaterialRequestBehavior?>(request);
    }

    public void SaveRequest(MaterialRequestBehavior request)
    {
        ArgumentNullException.ThrowIfNull(request);
        _requests[request.Id] = request;
    }

    public Task<IReadOnlyList<ExternalVendorBehavior>> ListVendorsAsync(
        Guid organisationId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<ExternalVendorBehavior> list = _vendors.Values
            .Where(v => v.OrganisationId == organisationId)
            .OrderBy(v => v.VendorName)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<ExternalVendorBehavior?> GetVendorAsync(
        Guid vendorId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _vendors.TryGetValue(vendorId, out var vendor);
        return Task.FromResult(vendor);
    }

    public void SaveVendor(ExternalVendorBehavior vendor)
    {
        ArgumentNullException.ThrowIfNull(vendor);
        _vendors[vendor.Id] = vendor;
    }

    public Task<IReadOnlyList<ExternalPurchaseOrderBehavior>> ListPurchaseOrdersAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<IReadOnlyList<ExternalPurchaseOrderBehavior>>([]);

        IReadOnlyList<ExternalPurchaseOrderBehavior> list = _pos.Values
            .Where(p => p.ProjectId == projectId)
            .OrderByDescending(p => p.IssuedAt)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<ExternalPurchaseOrderBehavior?> GetPurchaseOrderAsync(
        Guid projectId,
        Guid purchaseOrderId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<ExternalPurchaseOrderBehavior?>(null);

        if (!_pos.TryGetValue(purchaseOrderId, out var po) || po.ProjectId != projectId)
            return Task.FromResult<ExternalPurchaseOrderBehavior?>(null);

        return Task.FromResult<ExternalPurchaseOrderBehavior?>(po);
    }

    public Task<IReadOnlyList<PurchaseOrderLineBehavior>> ListPoLinesAsync(
        Guid purchaseOrderId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_poLines.TryGetValue(purchaseOrderId, out var lines))
            return Task.FromResult<IReadOnlyList<PurchaseOrderLineBehavior>>([]);

        return Task.FromResult<IReadOnlyList<PurchaseOrderLineBehavior>>(lines.ToList());
    }

    public void SavePurchaseOrder(
        ExternalPurchaseOrderBehavior po,
        IReadOnlyList<PurchaseOrderLineBehavior> lines,
        MaterialRequestBehavior linkedRequest)
    {
        ArgumentNullException.ThrowIfNull(po);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(linkedRequest);

        _pos[po.Id] = po;
        _poLines[po.Id] = lines.ToList();
        _requests[linkedRequest.Id] = linkedRequest;
    }

    public Task<IReadOnlyList<MaterialReceiptBehavior>> ListReceiptsAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<IReadOnlyList<MaterialReceiptBehavior>>([]);

        IReadOnlyList<MaterialReceiptBehavior> list = _receipts.Values
            .Where(r => r.ProjectId == projectId)
            .OrderByDescending(r => r.CreatedAt)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<MaterialReceiptBehavior?> GetReceiptAsync(
        Guid projectId,
        Guid receiptId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<MaterialReceiptBehavior?>(null);

        if (!_receipts.TryGetValue(receiptId, out var receipt) || receipt.ProjectId != projectId)
            return Task.FromResult<MaterialReceiptBehavior?>(null);

        return Task.FromResult<MaterialReceiptBehavior?>(receipt);
    }

    public void SaveReceipt(
        MaterialReceiptBehavior receipt,
        ExternalPurchaseOrderBehavior? updatedPo = null)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        _receipts[receipt.Id] = receipt;
        if (updatedPo is not null)
            _pos[updatedPo.Id] = updatedPo;
    }
}
