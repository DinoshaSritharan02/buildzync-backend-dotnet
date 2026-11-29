using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.Procurement;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Procurement;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Contractor PM Active Project material request review, external vendor directory, purchase orders, and GRN exception endpoints.
/// </summary>
public static class ContractorProcurementEndpoints
{
    public static IEndpointRouteBuilder MapContractorProcurementEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/materials/requests/{materialRequestId:guid}/review",
                ReviewMaterialRequest)
            .WithName("ReviewMaterialRequest")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM approves for quote or rejects a PendingPM material request.");

        app.MapGet("/v1/contractor/vendors", ListVendors)
            .WithName("ListExternalVendors")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("List external vendor directory for the PM organisation (no login surface).");

        app.MapGet(
                "/v1/contractor/vendors/{vendorId:guid}",
                GetVendor)
            .WithName("GetExternalVendor")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("Get one external vendor directory row (no login / contact leak as UserId).");

        app.MapPost("/v1/contractor/vendors", CreateVendor)
            .WithName("CreateExternalVendor")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM registers an external vendor directory record (no supplier portal).");

        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/purchase-orders",
                ListPurchaseOrders)
            .WithName("ListPurchaseOrders")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("List external purchase orders for a project.");

        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/purchase-orders/{purchaseOrderId:guid}",
                GetContractorPurchaseOrder)
            .WithName("GetContractorPurchaseOrder")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM reads one external purchase order summary.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/purchase-orders",
                IssuePurchaseOrder)
            .WithName("IssuePurchaseOrder")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM issues an external PO for an ApprovedForQuote material request.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/purchase-orders/{purchaseOrderId:guid}/transition",
                TransitionPurchaseOrder)
            .WithName("TransitionPurchaseOrder")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM transitions PO status (e.g. IssuedExternal → Delivered).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/purchase-orders/{purchaseOrderId:guid}/close",
                ClosePurchaseOrder)
            .WithName("ClosePurchaseOrder")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM closes a delivered/partial PO and marks the linked material request Fulfilled.");

        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/purchase-orders/{purchaseOrderId:guid}/receipts",
                ListPurchaseOrderReceipts)
            .WithName("ListPurchaseOrderReceipts")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("List GRN receipts linked to one purchase order.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/materials/receipts/{receiptId:guid}/review-exception",
                ReviewGrnException)
            .WithName("ReviewGrnException")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM resolves a GRN quantity exception without rewriting physical attestation.");

        return app;
    }

    private static async Task<IResult> ReviewMaterialRequest(
        Guid projectId,
        Guid materialRequestId,
        MaterialRequestReviewRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may review material requests.");

        if (request is null || string.IsNullOrWhiteSpace(request.Decision))
            return ActiveProjectHttpHelpers.BadRequest("decision is required (Approve or Reject).");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var existing = await workspace.GetRequestAsync(
            projectId, materialRequestId, gate.Actor, cancellationToken);
        if (existing is null)
            return Results.NotFound();

        ProcurementResult<MaterialRequestBehavior> reviewed;
        if (string.Equals(request.Decision, "Approve", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(request.Decision, "ApproveForQuote", StringComparison.OrdinalIgnoreCase))
        {
            reviewed = MaterialRequestService.ApproveForQuote(gate.Actor, existing, DateTimeOffset.UtcNow);
        }
        else if (string.Equals(request.Decision, "Reject", StringComparison.OrdinalIgnoreCase))
        {
            reviewed = MaterialRequestService.Reject(
                gate.Actor, existing, request.RejectionReason ?? string.Empty);
        }
        else
        {
            return ActiveProjectHttpHelpers.BadRequest($"Unknown decision '{request.Decision}'. Use Approve or Reject.");
        }

        if (!reviewed.IsSuccess)
            return ActiveProjectProcurementSharedEndpoints.ProcFailure(reviewed.Error!);

        workspace.SaveRequest(reviewed.Value!);
        return Results.Ok(ActiveProjectProcurementSharedEndpoints.ToRequestSummary(reviewed.Value!));
    }

    private static async Task<IResult> ListVendors(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var actorGate = await SyntheticActorEndpointGate.ResolveActorAsync(httpContext, actorFactory);
        if (actorGate.Error is not null)
            return actorGate.Error;

        if (actorGate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may list organisation vendors.");

        if (actorGate.Actor.OrganisationId is not Guid orgId)
            return ActiveProjectHttpHelpers.Forbidden("PM organisation scope is required for vendor directory.");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var vendors = await workspace.ListVendorsAsync(orgId, cancellationToken);
        var payload = vendors.Select(ActiveProjectProcurementSharedEndpoints.ToVendorSummary).ToList();
        return Results.Ok(payload);
    }

    private static async Task<IResult> GetVendor(
        Guid vendorId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var actorGate = await SyntheticActorEndpointGate.ResolveActorAsync(httpContext, actorFactory);
        if (actorGate.Error is not null)
            return actorGate.Error;

        if (actorGate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may load organisation vendors.");

        if (actorGate.Actor.OrganisationId is not Guid orgId)
            return ActiveProjectHttpHelpers.Forbidden("PM organisation scope is required for vendor directory.");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var vendor = await workspace.GetVendorAsync(vendorId, cancellationToken);
        if (vendor is null || vendor.OrganisationId != orgId)
            return Results.NotFound();

        return Results.Ok(ActiveProjectProcurementSharedEndpoints.ToVendorSummary(vendor));
    }

    private static async Task<IResult> CreateVendor(
        ExternalVendorCreateRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var actorGate = await SyntheticActorEndpointGate.ResolveActorAsync(httpContext, actorFactory);
        if (actorGate.Error is not null)
            return actorGate.Error;

        if (actorGate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may register organisation vendors.");

        if (actorGate.Actor.OrganisationId is not Guid orgId)
            return ActiveProjectHttpHelpers.Forbidden("PM organisation scope is required for vendor directory.");

        if (request is null ||
            string.IsNullOrWhiteSpace(request.VendorName) ||
            string.IsNullOrWhiteSpace(request.Category) ||
            string.IsNullOrWhiteSpace(request.ContactPerson) ||
            string.IsNullOrWhiteSpace(request.Phone))
        {
            return ActiveProjectHttpHelpers.BadRequest("vendorName, category, contactPerson, and phone are required.");
        }

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        await Task.CompletedTask;
        var vendor = new ExternalVendorBehavior(
            Guid.NewGuid(),
            orgId,
            request.VendorName.Trim(),
            request.ContactPerson.Trim(),
            request.Phone.Trim(),
            request.Category.Trim(),
            IsActive: true,
            Email: string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim());

        workspace.SaveVendor(vendor);
        return Results.Ok(ActiveProjectProcurementSharedEndpoints.ToVendorSummary(vendor));
    }

    private static async Task<IResult> ListPurchaseOrderReceipts(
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

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var po = await workspace.GetPurchaseOrderAsync(
            projectId, purchaseOrderId, gate.Actor!, cancellationToken);
        if (po is null)
            return Results.NotFound();

        var items = await workspace.ListReceiptsAsync(projectId, gate.Actor!, cancellationToken);
        var linked = items
            .Where(r => r.PurchaseOrderId == purchaseOrderId)
            .Select(ActiveProjectProcurementSharedEndpoints.ToReceiptSummaryPlaceholder)
            .ToList();
        return Results.Ok(linked);
    }

    private static async Task<IResult> GetContractorPurchaseOrder(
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

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may load contractor PO summary.");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var po = await workspace.GetPurchaseOrderAsync(
            projectId, purchaseOrderId, gate.Actor, cancellationToken);
        return po is null ? Results.NotFound() : Results.Ok(ActiveProjectProcurementSharedEndpoints.ToPoSummary(po));
    }

    private static async Task<IResult> ListPurchaseOrders(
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

        if (gate.Actor!.Role is not (ActorRole.ContractorPm or ActorRole.SiteSupervisor))
            return ActiveProjectHttpHelpers.Forbidden("Only Contractor PM or Site Supervisor may list purchase orders.");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var items = await workspace.ListPurchaseOrdersAsync(projectId, gate.Actor, cancellationToken);
        return Results.Ok(items.Select(ActiveProjectProcurementSharedEndpoints.ToPoSummary).ToList());
    }

    private static async Task<IResult> IssuePurchaseOrder(
        Guid projectId,
        PurchaseOrderIssueRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may issue external purchase orders.");

        if (request is null)
            return ActiveProjectHttpHelpers.BadRequest("Request body is required.");

        if (gate.Actor.OrganisationId is not Guid orgId)
            return ActiveProjectHttpHelpers.Forbidden("PM organisation scope is required to issue a PO.");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var materialRequest = await workspace.GetRequestAsync(
            projectId, request.MaterialRequestId, gate.Actor, cancellationToken);
        if (materialRequest is null)
            return Results.NotFound();

        var vendor = await workspace.GetVendorAsync(request.VendorId, cancellationToken);
        if (vendor is null)
            return Results.NotFound();

        var issued = PurchaseOrderService.Issue(
            gate.Actor,
            materialRequest,
            vendor,
            orgId,
            request.PoNumber,
            request.TotalAmountMinorUnits,
            request.ExpectedDeliveryDate,
            DateTimeOffset.UtcNow);

        if (!issued.IsSuccess)
            return ActiveProjectProcurementSharedEndpoints.ProcFailure(issued.Error!);

        var result = issued.Value!;
        var line = new PurchaseOrderLineBehavior(
            Guid.NewGuid(),
            result.PurchaseOrder.Id,
            ItemCode: ActiveProjectProcurementSharedEndpoints.TruncateCode(materialRequest.MaterialName),
            ItemDescription: materialRequest.MaterialName,
            Unit: materialRequest.Unit,
            OrderedQty: materialRequest.RequestedQty);

        workspace.SavePurchaseOrder(result.PurchaseOrder, [line], result.MaterialRequest);
        return Results.Ok(ActiveProjectProcurementSharedEndpoints.ToPoSummary(result.PurchaseOrder));
    }

    private static async Task<IResult> TransitionPurchaseOrder(
        Guid projectId,
        Guid purchaseOrderId,
        PurchaseOrderTransitionRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may transition purchase orders.");

        if (request is null || string.IsNullOrWhiteSpace(request.TargetStatus))
            return ActiveProjectHttpHelpers.BadRequest("targetStatus and expectedRowVersion are required.");

        if (!Enum.TryParse<PurchaseOrderStatus>(request.TargetStatus, ignoreCase: true, out var target))
            return ActiveProjectHttpHelpers.BadRequest($"Unknown PO status '{request.TargetStatus}'.");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var po = await workspace.GetPurchaseOrderAsync(
            projectId, purchaseOrderId, gate.Actor, cancellationToken);
        if (po is null)
            return Results.NotFound();

        var linked = await workspace.GetRequestAsync(
            projectId, po.MaterialRequestId, gate.Actor, cancellationToken);
        if (linked is null)
            return Results.NotFound();

        var transitioned = PurchaseOrderService.Transition(
            gate.Actor, po, target, request.ExpectedRowVersion);
        if (!transitioned.IsSuccess)
            return ActiveProjectProcurementSharedEndpoints.ProcFailure(transitioned.Error!);

        var lines = await workspace.ListPoLinesAsync(purchaseOrderId, cancellationToken);
        workspace.SavePurchaseOrder(transitioned.Value!, lines, linked);
        return Results.Ok(ActiveProjectProcurementSharedEndpoints.ToPoSummary(transitioned.Value!));
    }

    private static async Task<IResult> ClosePurchaseOrder(
        Guid projectId,
        Guid purchaseOrderId,
        PurchaseOrderCloseRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may close purchase orders.");

        if (request is null)
            return ActiveProjectHttpHelpers.BadRequest("expectedRowVersion is required.");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var po = await workspace.GetPurchaseOrderAsync(
            projectId, purchaseOrderId, gate.Actor, cancellationToken);
        if (po is null)
            return Results.NotFound();

        var linked = await workspace.GetRequestAsync(
            projectId, po.MaterialRequestId, gate.Actor, cancellationToken);
        if (linked is null)
            return Results.NotFound();

        var closed = PurchaseOrderService.CloseAndFulfill(
            gate.Actor, po, linked, request.ExpectedRowVersion);
        if (!closed.IsSuccess)
            return ActiveProjectProcurementSharedEndpoints.ProcFailure(closed.Error!);

        var lines = await workspace.ListPoLinesAsync(purchaseOrderId, cancellationToken);
        workspace.SavePurchaseOrder(closed.Value!.Po, lines, closed.Value.Request);
        return Results.Ok(ActiveProjectProcurementSharedEndpoints.ToPoSummary(closed.Value.Po));
    }

    private static async Task<IResult> ReviewGrnException(
        Guid projectId,
        Guid receiptId,
        GrnExceptionReviewRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may resolve GRN quantity exceptions.");

        if (request is null)
            return ActiveProjectHttpHelpers.BadRequest("resolutionNote is required.");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var receipt = await workspace.GetReceiptAsync(projectId, receiptId, gate.Actor, cancellationToken);
        if (receipt is null)
            return Results.NotFound();

        var resolved = GoodsReceiptService.ResolveExceptionByPm(
            gate.Actor, receipt, request.ResolutionNote);
        if (!resolved.IsSuccess)
            return ActiveProjectProcurementSharedEndpoints.ProcFailure(resolved.Error!);

        var next = resolved.Value!;
        // Physical attestor must remain the Supervisor who recorded the GRN.
        if (next.GateKeeperSupervisorUserId != receipt.GateKeeperSupervisorUserId)
        {
            return ActiveProjectHttpHelpers.DomainError(
                "Procurement mutation rejected",
                StatusCodes.Status409Conflict,
                ProcurementErrorCode.PmCannotAttestPhysical.ToString(),
                "PM resolve must not rewrite the physical GRN attestor.");
        }

        workspace.SaveReceipt(next);
        return Results.Ok(ActiveProjectProcurementSharedEndpoints.ToReceiptSummary(next, hasQuantityException: false));
    }
}
