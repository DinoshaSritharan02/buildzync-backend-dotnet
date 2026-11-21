using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.Procurement;

/// <summary>M6-01 external PO lifecycle. Vendor is an external record — no supplier portal.</summary>
public static class PurchaseOrderService
{
    public static ProcurementResult<PurchaseOrderIssueResult> Issue(
        ActorContext pm,
        MaterialRequestBehavior request,
        ExternalVendorBehavior vendor,
        Guid organisationId,
        string poNumber,
        long totalAmountMinorUnits,
        DateOnly expectedDeliveryDate,
        DateTimeOffset issuedAt,
        Guid? poId = null)
    {
        var scope = ProcurementActorScope.EnsureAssignedPm(pm, request.ProjectId);
        if (!scope.IsSuccess)
            return ProcurementResult<PurchaseOrderIssueResult>.Fail(scope.Error!.Code, scope.Error.Message);

        if (request.Status != MaterialRequestStatus.ApprovedForQuote)
        {
            return ProcurementResult<PurchaseOrderIssueResult>.Fail(
                ProcurementErrorCode.InvalidRequestState,
                $"PO issue requires ApprovedForQuote request, was {request.Status}.");
        }

        if (!vendor.IsActive || vendor.OrganisationId != organisationId)
        {
            return ProcurementResult<PurchaseOrderIssueResult>.Fail(
                ProcurementErrorCode.ValidationFailed,
                "PO requires an active external vendor in the PM organisation directory.");
        }

        if (string.IsNullOrWhiteSpace(poNumber) || totalAmountMinorUnits < 0)
        {
            return ProcurementResult<PurchaseOrderIssueResult>.Fail(
                ProcurementErrorCode.ValidationFailed,
                "po_number is required and total_amount_minor_units cannot be negative.");
        }

        // Ensure vendor record has no login surface
        if (typeof(ExternalVendorBehavior).GetProperty("UserId") is not null)
        {
            return ProcurementResult<PurchaseOrderIssueResult>.Fail(
                ProcurementErrorCode.SupplierLoginDenied,
                "Vendor entity must not carry a login UserId.");
        }

        var ordered = MaterialRequestService.MarkOrdered(request);
        if (!ordered.IsSuccess)
            return ProcurementResult<PurchaseOrderIssueResult>.Fail(ordered.Error!.Code, ordered.Error.Message);

        var po = new ExternalPurchaseOrderBehavior(
            poId ?? Guid.NewGuid(),
            request.ProjectId,
            organisationId,
            vendor.Id,
            poNumber.Trim(),
            request.Id,
            totalAmountMinorUnits,
            PurchaseOrderStatus.IssuedExternal,
            expectedDeliveryDate,
            pm.UserId,
            issuedAt);

        return ProcurementResult<PurchaseOrderIssueResult>.Ok(
            new PurchaseOrderIssueResult(po, ordered.Value!));
    }

    public static ProcurementResult<ExternalPurchaseOrderBehavior> Transition(
        ActorContext pm,
        ExternalPurchaseOrderBehavior po,
        PurchaseOrderStatus toStatus,
        long expectedRowVersion)
    {
        var scope = ProcurementActorScope.EnsureAssignedPm(pm, po.ProjectId);
        if (!scope.IsSuccess)
            return ProcurementResult<ExternalPurchaseOrderBehavior>.Fail(scope.Error!.Code, scope.Error.Message);

        if (expectedRowVersion != po.RowVersion)
        {
            return ProcurementResult<ExternalPurchaseOrderBehavior>.Fail(
                ProcurementErrorCode.StaleRevision,
                $"Stale PO row_version: expected {expectedRowVersion}, actual {po.RowVersion}.");
        }

        if (!CanTransition(po.Status, toStatus))
        {
            return ProcurementResult<ExternalPurchaseOrderBehavior>.Fail(
                ProcurementErrorCode.InvalidPoState,
                $"PO transition {po.Status} → {toStatus} is not allowed.");
        }

        return ProcurementResult<ExternalPurchaseOrderBehavior>.Ok(po with
        {
            Status = toStatus,
            RowVersion = po.RowVersion + 1
        });
    }

    public static ProcurementResult<(ExternalPurchaseOrderBehavior Po, MaterialRequestBehavior Request)> CloseAndFulfill(
        ActorContext pm,
        ExternalPurchaseOrderBehavior po,
        MaterialRequestBehavior request,
        long expectedRowVersion)
    {
        var closed = Transition(pm, po, PurchaseOrderStatus.Closed, expectedRowVersion);
        if (!closed.IsSuccess)
            return ProcurementResult<(ExternalPurchaseOrderBehavior, MaterialRequestBehavior)>.Fail(
                closed.Error!.Code, closed.Error.Message);

        if (request.Id != po.MaterialRequestId)
        {
            return ProcurementResult<(ExternalPurchaseOrderBehavior, MaterialRequestBehavior)>.Fail(
                ProcurementErrorCode.ValidationFailed,
                "Material request does not match PO.material_request_id.");
        }

        // Delivered or Ordered may fulfill; require Ordered/partially path first in normal flow —
        // CloseAndFulfill expects request already Ordered.
        var fulfilled = MaterialRequestService.MarkFulfilled(request);
        if (!fulfilled.IsSuccess)
            return ProcurementResult<(ExternalPurchaseOrderBehavior, MaterialRequestBehavior)>.Fail(
                fulfilled.Error!.Code, fulfilled.Error.Message);

        return ProcurementResult<(ExternalPurchaseOrderBehavior, MaterialRequestBehavior)>.Ok(
            (closed.Value!, fulfilled.Value!));
    }

    private static bool CanTransition(PurchaseOrderStatus from, PurchaseOrderStatus to) =>
        (from, to) switch
        {
            (PurchaseOrderStatus.IssuedExternal, PurchaseOrderStatus.PartiallyDelivered) => true,
            (PurchaseOrderStatus.IssuedExternal, PurchaseOrderStatus.Delivered) => true,
            (PurchaseOrderStatus.PartiallyDelivered, PurchaseOrderStatus.Delivered) => true,
            (PurchaseOrderStatus.Delivered, PurchaseOrderStatus.Closed) => true,
            (PurchaseOrderStatus.PartiallyDelivered, PurchaseOrderStatus.Closed) => true,
            _ => false
        };
}
