using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.Procurement;

/// <summary>M6-01 material request create + PM approve/reject (Auth-independent).</summary>
public static class MaterialRequestService
{
    public static ProcurementResult<MaterialRequestBehavior> Create(
        ActorContext supervisor,
        Guid projectId,
        Guid taskId,
        string materialName,
        string specification,
        string unit,
        decimal requestedQty,
        DateOnly needByDate,
        DateTimeOffset createdAt,
        Guid? requestId = null)
    {
        var scope = ProcurementActorScope.EnsureAssignedSupervisor(supervisor, projectId);
        if (!scope.IsSuccess)
            return ProcurementResult<MaterialRequestBehavior>.Fail(scope.Error!.Code, scope.Error.Message);

        if (string.IsNullOrWhiteSpace(materialName) ||
            string.IsNullOrWhiteSpace(specification) ||
            string.IsNullOrWhiteSpace(unit))
        {
            return ProcurementResult<MaterialRequestBehavior>.Fail(
                ProcurementErrorCode.ValidationFailed,
                "material_name, specification and unit are required.");
        }

        if (requestedQty <= 0)
        {
            return ProcurementResult<MaterialRequestBehavior>.Fail(
                ProcurementErrorCode.ValidationFailed,
                "requested_qty must be greater than zero.");
        }

        var request = new MaterialRequestBehavior(
            requestId ?? Guid.NewGuid(),
            projectId,
            taskId,
            supervisor.UserId,
            materialName.Trim(),
            specification.Trim(),
            unit.Trim(),
            requestedQty,
            needByDate,
            MaterialRequestStatus.PendingPM,
            createdAt);

        return ProcurementResult<MaterialRequestBehavior>.Ok(request);
    }

    public static ProcurementResult<MaterialRequestBehavior> ApproveForQuote(
        ActorContext pm,
        MaterialRequestBehavior request,
        DateTimeOffset reviewedAt)
    {
        var scope = ProcurementActorScope.EnsureAssignedPm(pm, request.ProjectId);
        if (!scope.IsSuccess)
            return ProcurementResult<MaterialRequestBehavior>.Fail(scope.Error!.Code, scope.Error.Message);

        if (request.Status != MaterialRequestStatus.PendingPM)
        {
            return ProcurementResult<MaterialRequestBehavior>.Fail(
                ProcurementErrorCode.InvalidRequestState,
                $"ApproveForQuote requires PendingPM, was {request.Status}.");
        }

        return ProcurementResult<MaterialRequestBehavior>.Ok(request with
        {
            Status = MaterialRequestStatus.ApprovedForQuote,
            ReviewedByPmUserId = pm.UserId,
            RejectionReason = null
        });
    }

    public static ProcurementResult<MaterialRequestBehavior> Reject(
        ActorContext pm,
        MaterialRequestBehavior request,
        string reason)
    {
        var scope = ProcurementActorScope.EnsureAssignedPm(pm, request.ProjectId);
        if (!scope.IsSuccess)
            return ProcurementResult<MaterialRequestBehavior>.Fail(scope.Error!.Code, scope.Error.Message);

        if (request.Status != MaterialRequestStatus.PendingPM)
        {
            return ProcurementResult<MaterialRequestBehavior>.Fail(
                ProcurementErrorCode.InvalidRequestState,
                $"Reject requires PendingPM, was {request.Status}.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return ProcurementResult<MaterialRequestBehavior>.Fail(
                ProcurementErrorCode.ValidationFailed,
                "rejection reason is required.");
        }

        return ProcurementResult<MaterialRequestBehavior>.Ok(request with
        {
            Status = MaterialRequestStatus.Rejected,
            ReviewedByPmUserId = pm.UserId,
            RejectionReason = reason.Trim()
        });
    }

    public static ProcurementResult<MaterialRequestBehavior> MarkOrdered(MaterialRequestBehavior request)
    {
        if (request.Status != MaterialRequestStatus.ApprovedForQuote)
        {
            return ProcurementResult<MaterialRequestBehavior>.Fail(
                ProcurementErrorCode.InvalidRequestState,
                $"MarkOrdered requires ApprovedForQuote, was {request.Status}.");
        }

        return ProcurementResult<MaterialRequestBehavior>.Ok(
            request with { Status = MaterialRequestStatus.Ordered });
    }

    public static ProcurementResult<MaterialRequestBehavior> MarkFulfilled(MaterialRequestBehavior request)
    {
        if (request.Status != MaterialRequestStatus.Ordered)
        {
            return ProcurementResult<MaterialRequestBehavior>.Fail(
                ProcurementErrorCode.InvalidRequestState,
                $"MarkFulfilled requires Ordered, was {request.Status}.");
        }

        return ProcurementResult<MaterialRequestBehavior>.Ok(
            request with { Status = MaterialRequestStatus.Fulfilled });
    }
}
