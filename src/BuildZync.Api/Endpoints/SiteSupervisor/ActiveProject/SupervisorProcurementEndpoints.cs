using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.Procurement;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Procurement;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Site Supervisor Active Project material request creation, redacted PO views, and physical GRN attestation endpoints.
/// </summary>
public static class SupervisorProcurementEndpoints
{
    public static IEndpointRouteBuilder MapSupervisorProcurementEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/supervisor/projects/{projectId:guid}/materials/requests",
                CreateMaterialRequest)
            .WithName("CreateMaterialRequest")
            .WithTags(ActiveProjectRoleTags.Supervisor)
            .WithSummary("Supervisor creates a material request against a project task.");

        app.MapGet(
                "/v1/supervisor/projects/{projectId:guid}/purchase-orders",
                ListSupervisorPurchaseOrders)
            .WithName("ListSupervisorPurchaseOrders")
            .WithTags(ActiveProjectRoleTags.Supervisor)
            .WithSummary("Supervisor lists project POs (amounts redacted — physical GRN prep).");

        app.MapGet(
                "/v1/supervisor/projects/{projectId:guid}/purchase-orders/{purchaseOrderId:guid}",
                GetPurchaseOrderDetail)
            .WithName("GetSupervisorPurchaseOrder")
            .WithTags(ActiveProjectRoleTags.Supervisor)
            .WithSummary("Supervisor reads PO + lines for physical GRN attestation.");

        app.MapPost(
                "/v1/supervisor/projects/{projectId:guid}/purchase-orders/{purchaseOrderId:guid}/receive-grn",
                ReceiveGrn)
            .WithName("ReceiveGoodsReceipt")
            .WithTags(ActiveProjectRoleTags.Supervisor)
            .WithSummary("Supervisor attests physical GRN (PM cannot impersonate gate receipt).");

        return app;
    }

    private static async Task<IResult> CreateMaterialRequest(
        Guid projectId,
        MaterialRequestCreateRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.SiteSupervisor)
            return ActiveProjectHttpHelpers.Forbidden("Only the assigned Site Supervisor may create material requests.");

        if (request is null)
            return ActiveProjectHttpHelpers.BadRequest("Request body is required.");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var created = MaterialRequestService.Create(
            gate.Actor,
            projectId,
            request.TaskId,
            request.MaterialName,
            request.Specification,
            request.Unit,
            request.RequestedQty,
            request.NeedByDate,
            DateTimeOffset.UtcNow);

        if (!created.IsSuccess)
            return ActiveProjectProcurementSharedEndpoints.ProcFailure(created.Error!);

        workspace.SaveRequest(created.Value!);
        return Results.Ok(ActiveProjectProcurementSharedEndpoints.ToRequestSummary(created.Value!));
    }

    private static async Task<IResult> ListSupervisorPurchaseOrders(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.SiteSupervisor)
            return ActiveProjectHttpHelpers.Forbidden("Only the Site Supervisor may list supervisor PO views.");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var items = await workspace.ListPurchaseOrdersAsync(projectId, gate.Actor, cancellationToken);
        // Amounts redacted for physical GRN prep (Supervisor must not use PM commercial totals).
        var payload = items.Select(po => ActiveProjectProcurementSharedEndpoints.ToPoSummary(po) with { TotalAmountMinorUnits = 0 }).ToList();
        return Results.Ok(payload);
    }

    private static async Task<IResult> GetPurchaseOrderDetail(
        Guid projectId,
        Guid purchaseOrderId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.SiteSupervisor)
            return ActiveProjectHttpHelpers.Forbidden("Only the assigned Site Supervisor may load PO detail for GRN.");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var po = await workspace.GetPurchaseOrderAsync(
            projectId, purchaseOrderId, gate.Actor, cancellationToken);
        if (po is null)
            return Results.NotFound();

        var lines = await workspace.ListPoLinesAsync(purchaseOrderId, cancellationToken);
        // Amounts redacted for physical GRN prep (Supervisor must not see PM commercial totals).
        return Results.Ok(new PurchaseOrderDetailDto(
            po.Id,
            po.ProjectId,
            po.MaterialRequestId,
            po.VendorId,
            po.PoNumber,
            0L,
            po.Status.ToString(),
            po.ExpectedDeliveryDate,
            po.RowVersion,
            lines.Select(l => new PurchaseOrderLineDto(
                l.Id, l.ItemCode, l.ItemDescription, l.Unit, l.OrderedQty)).ToList()));
    }

    private static async Task<IResult> ReceiveGrn(
        Guid projectId,
        Guid purchaseOrderId,
        GoodsReceiptRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (request is null || request.Lines is null || request.Lines.Count == 0)
            return ActiveProjectHttpHelpers.BadRequest("GRN body with at least one line is required.");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var po = await workspace.GetPurchaseOrderAsync(
            projectId, purchaseOrderId, gate.Actor!, cancellationToken);
        if (po is null)
            return Results.NotFound();

        var poLines = await workspace.ListPoLinesAsync(purchaseOrderId, cancellationToken);
        var receiptLines = request.Lines.Select(l => new MaterialReceiptLineBehavior(
            Guid.NewGuid(),
            l.PurchaseOrderLineId,
            l.ArrivedQty,
            l.AcceptedQty,
            l.RejectedQty,
            l.DamagedQty,
            l.Notes)).ToList();

        var attested = GoodsReceiptService.AttestPhysicalReceipt(
            gate.Actor!,
            po,
            poLines,
            request.GrnNumber,
            request.ReceivedDate,
            request.DeliveryNoteNo,
            request.VehicleNo,
            receiptLines,
            DateTimeOffset.UtcNow,
            request.DiscrepanciesNote);

        if (!attested.IsSuccess)
            return ActiveProjectProcurementSharedEndpoints.ProcFailure(attested.Error!);

        var result = attested.Value!;
        ExternalPurchaseOrderBehavior? updatedPo = null;
        if (result.SuggestedPoStatus != po.Status)
        {
            updatedPo = po with
            {
                Status = result.SuggestedPoStatus,
                RowVersion = po.RowVersion + 1
            };
        }

        workspace.SaveReceipt(result.Receipt, updatedPo);
        return Results.Ok(ActiveProjectProcurementSharedEndpoints.ToReceiptSummary(
            result.Receipt, result.HasQuantityException));
    }
}
