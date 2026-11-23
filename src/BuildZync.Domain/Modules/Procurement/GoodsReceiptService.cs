using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.Procurement;

/// <summary>
/// M6-02 Supervisor-attested physical GRN with over/short/damaged quantity exceptions.
/// Only assigned Site Supervisor may attest; PM review is separate and cannot impersonate receipt.
/// </summary>
public static class GoodsReceiptService
{
    public static ProcurementResult<GoodsReceiptAttestationResult> AttestPhysicalReceipt(
        ActorContext actor,
        ExternalPurchaseOrderBehavior po,
        IReadOnlyList<PurchaseOrderLineBehavior> poLines,
        string grnNumber,
        DateOnly receivedDate,
        string deliveryNoteNo,
        string vehicleNo,
        IReadOnlyList<MaterialReceiptLineBehavior> lines,
        DateTimeOffset createdAt,
        string? discrepanciesNote = null,
        Guid? receiptId = null)
    {
        if (actor.Role == ActorRole.ContractorPm)
        {
            return ProcurementResult<GoodsReceiptAttestationResult>.Fail(
                ProcurementErrorCode.PmCannotAttestPhysical,
                "Contractor PM cannot attest physical GRN; assigned Supervisor only.");
        }

        var scope = ProcurementActorScope.EnsureAssignedSupervisor(actor, po.ProjectId);
        if (!scope.IsSuccess)
            return ProcurementResult<GoodsReceiptAttestationResult>.Fail(scope.Error!.Code, scope.Error.Message);

        if (po.Status is PurchaseOrderStatus.Closed)
        {
            return ProcurementResult<GoodsReceiptAttestationResult>.Fail(
                ProcurementErrorCode.InvalidPoState,
                "Cannot attest GRN against a Closed PO.");
        }

        if (string.IsNullOrWhiteSpace(grnNumber) ||
            string.IsNullOrWhiteSpace(deliveryNoteNo) ||
            string.IsNullOrWhiteSpace(vehicleNo))
        {
            return ProcurementResult<GoodsReceiptAttestationResult>.Fail(
                ProcurementErrorCode.ValidationFailed,
                "grn_number, delivery_note_no and vehicle_no are required.");
        }

        if (lines.Count == 0)
        {
            return ProcurementResult<GoodsReceiptAttestationResult>.Fail(
                ProcurementErrorCode.InvalidGrn,
                "GRN requires at least one receipt line.");
        }

        var linesByPoLine = poLines.ToDictionary(l => l.Id);
        var exceptions = new List<QuantityException>();
        decimal totalOrdered = 0;
        decimal totalAccepted = 0;

        foreach (var line in lines)
        {
            if (!linesByPoLine.TryGetValue(line.PurchaseOrderLineId, out var poLine) ||
                poLine.PurchaseOrderId != po.Id)
            {
                return ProcurementResult<GoodsReceiptAttestationResult>.Fail(
                    ProcurementErrorCode.InvalidGrn,
                    $"Receipt line references unknown PO line '{line.PurchaseOrderLineId}'.");
            }

            if (line.ArrivedQty < 0 || line.AcceptedQty < 0 || line.RejectedQty < 0 || line.DamagedQty < 0)
            {
                return ProcurementResult<GoodsReceiptAttestationResult>.Fail(
                    ProcurementErrorCode.InvalidGrn,
                    "Receipt quantities cannot be negative.");
            }

            if (line.AcceptedQty + line.RejectedQty + line.DamagedQty > line.ArrivedQty)
            {
                return ProcurementResult<GoodsReceiptAttestationResult>.Fail(
                    ProcurementErrorCode.InvalidGrn,
                    $"accepted+rejected+damaged ({line.AcceptedQty + line.RejectedQty + line.DamagedQty}) exceeds arrived ({line.ArrivedQty}) for line '{poLine.ItemCode}'.");
            }

            totalOrdered += poLine.OrderedQty;
            totalAccepted += line.AcceptedQty;

            var exception = ClassifyException(poLine, line);
            if (exception is not null)
                exceptions.Add(exception);
        }

        var condition = DeriveCondition(exceptions, lines);
        var reviewStatus = exceptions.Count > 0
            ? GrnReviewStatus.ExceptionPending
            : GrnReviewStatus.Submitted;

        var receipt = new MaterialReceiptBehavior(
            receiptId ?? Guid.NewGuid(),
            po.Id,
            po.ProjectId,
            actor.UserId,
            grnNumber.Trim(),
            receivedDate,
            deliveryNoteNo.Trim(),
            vehicleNo.Trim(),
            condition,
            reviewStatus,
            createdAt,
            lines,
            discrepanciesNote,
            PublishedToOwner: false);

        var suggestedPoStatus = totalAccepted <= 0
            ? po.Status
            : totalAccepted < totalOrdered
                ? PurchaseOrderStatus.PartiallyDelivered
                : PurchaseOrderStatus.Delivered;

        return ProcurementResult<GoodsReceiptAttestationResult>.Ok(
            new GoodsReceiptAttestationResult(
                receipt,
                exceptions,
                suggestedPoStatus,
                HasQuantityException: exceptions.Count > 0));
    }

    public static ProcurementResult<MaterialReceiptBehavior> ResolveExceptionByPm(
        ActorContext pm,
        MaterialReceiptBehavior receipt,
        string resolutionNote)
    {
        var scope = ProcurementActorScope.EnsureAssignedPm(pm, receipt.ProjectId);
        if (!scope.IsSuccess)
            return ProcurementResult<MaterialReceiptBehavior>.Fail(scope.Error!.Code, scope.Error.Message);

        if (receipt.ReviewStatus != GrnReviewStatus.ExceptionPending)
        {
            return ProcurementResult<MaterialReceiptBehavior>.Fail(
                ProcurementErrorCode.InvalidGrn,
                $"PM resolve requires ExceptionPending, was {receipt.ReviewStatus}.");
        }

        if (string.IsNullOrWhiteSpace(resolutionNote))
        {
            return ProcurementResult<MaterialReceiptBehavior>.Fail(
                ProcurementErrorCode.ValidationFailed,
                "resolution note is required.");
        }

        // PM resolves commercial exception — does not rewrite physical attestation actor.
        return ProcurementResult<MaterialReceiptBehavior>.Ok(receipt with
        {
            ReviewStatus = GrnReviewStatus.Resolved,
            DiscrepanciesNote = string.IsNullOrWhiteSpace(receipt.DiscrepanciesNote)
                ? resolutionNote.Trim()
                : $"{receipt.DiscrepanciesNote} | PM: {resolutionNote.Trim()}"
        });
    }

    private static QuantityException? ClassifyException(PurchaseOrderLineBehavior poLine, MaterialReceiptLineBehavior line)
    {
        if (line.RejectedQty > 0 || line.DamagedQty > 0)
        {
            return new QuantityException(
                poLine.Id, poLine.ItemCode, QuantityExceptionKind.DamagedOrRejected,
                poLine.OrderedQty, line.ArrivedQty, line.AcceptedQty, line.RejectedQty, line.DamagedQty,
                StockAdjustmentQty: line.AcceptedQty);
        }

        if (line.ArrivedQty > poLine.OrderedQty)
        {
            return new QuantityException(
                poLine.Id, poLine.ItemCode, QuantityExceptionKind.OverCount,
                poLine.OrderedQty, line.ArrivedQty, line.AcceptedQty, line.RejectedQty, line.DamagedQty,
                StockAdjustmentQty: line.AcceptedQty);
        }

        if (line.ArrivedQty < poLine.OrderedQty || line.AcceptedQty < poLine.OrderedQty)
        {
            return new QuantityException(
                poLine.Id, poLine.ItemCode, QuantityExceptionKind.ShortCount,
                poLine.OrderedQty, line.ArrivedQty, line.AcceptedQty, line.RejectedQty, line.DamagedQty,
                StockAdjustmentQty: line.AcceptedQty);
        }

        return null;
    }

    private static ReceiptConditionStatus DeriveCondition(
        IReadOnlyList<QuantityException> exceptions,
        IReadOnlyList<MaterialReceiptLineBehavior> lines)
    {
        if (exceptions.Any(e => e.Kind == QuantityExceptionKind.DamagedOrRejected) ||
            lines.Any(l => l.RejectedQty > 0 || l.DamagedQty > 0))
            return ReceiptConditionStatus.DamagedRejected;

        if (exceptions.Any(e => e.Kind == QuantityExceptionKind.OverCount))
            return ReceiptConditionStatus.OverDelivery;

        if (exceptions.Any(e => e.Kind == QuantityExceptionKind.ShortCount))
            return ReceiptConditionStatus.ShortDelivery;

        return ReceiptConditionStatus.SoundCondition;
    }
}
