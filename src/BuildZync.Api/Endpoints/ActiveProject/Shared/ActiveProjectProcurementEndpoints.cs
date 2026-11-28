using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.Procurement;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Procurement;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Batch-7 procurement HTTP: material request → PM review → external PO → Supervisor GRN.
/// Vendors are external directory records only (no supplier portal / login).
/// </summary>
public static class ActiveProjectProcurementEndpoints
{
    public static IEndpointRouteBuilder MapActiveProjectProcurementEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/projects/{projectId:guid}/materials/requests", ListMaterialRequests)
            .WithName("ListMaterialRequests")
            .WithTags("ActiveProject-Shared")
            .WithSummary("List material requests for a project (assigned actors only).");

        app.MapGet(
                "/v1/projects/{projectId:guid}/materials/requests/{materialRequestId:guid}",
                GetMaterialRequest)
            .WithName("GetMaterialRequest")
            .WithTags("ActiveProject-Shared")
            .WithSummary("Get one material request.");

        app.MapPost(
                "/v1/supervisor/projects/{projectId:guid}/materials/requests",
                CreateMaterialRequest)
            .WithName("CreateMaterialRequest")
            .WithTags("ActiveProject-Supervisor")
            .WithSummary("Supervisor creates a material request against a project task.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/materials/requests/{materialRequestId:guid}/review",
                ReviewMaterialRequest)
            .WithName("ReviewMaterialRequest")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM approves for quote or rejects a PendingPM material request.");

        app.MapGet("/v1/contractor/vendors", ListVendors)
            .WithName("ListExternalVendors")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("List external vendor directory for the PM organisation (no login surface).");

        app.MapGet(
                "/v1/contractor/vendors/{vendorId:guid}",
                GetVendor)
            .WithName("GetExternalVendor")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("Get one external vendor directory row (no login / contact leak as UserId).");

        app.MapPost("/v1/contractor/vendors", CreateVendor)
            .WithName("CreateExternalVendor")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM registers an external vendor directory record (no supplier portal).");

        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/purchase-orders",
                ListPurchaseOrders)
            .WithName("ListPurchaseOrders")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("List external purchase orders for a project.");

        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/purchase-orders/{purchaseOrderId:guid}",
                GetContractorPurchaseOrder)
            .WithName("GetContractorPurchaseOrder")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM reads one external purchase order summary.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/purchase-orders",
                IssuePurchaseOrder)
            .WithName("IssuePurchaseOrder")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM issues an external PO for an ApprovedForQuote material request.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/purchase-orders/{purchaseOrderId:guid}/transition",
                TransitionPurchaseOrder)
            .WithName("TransitionPurchaseOrder")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM transitions PO status (e.g. IssuedExternal → Delivered).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/purchase-orders/{purchaseOrderId:guid}/close",
                ClosePurchaseOrder)
            .WithName("ClosePurchaseOrder")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM closes a delivered/partial PO and marks the linked material request Fulfilled.");

        app.MapGet(
                "/v1/supervisor/projects/{projectId:guid}/purchase-orders",
                ListSupervisorPurchaseOrders)
            .WithName("ListSupervisorPurchaseOrders")
            .WithTags("ActiveProject-Supervisor")
            .WithSummary("Supervisor lists project POs (amounts redacted — physical GRN prep).");

        app.MapGet(
                "/v1/supervisor/projects/{projectId:guid}/purchase-orders/{purchaseOrderId:guid}",
                GetPurchaseOrderDetail)
            .WithName("GetSupervisorPurchaseOrder")
            .WithTags("ActiveProject-Supervisor")
            .WithSummary("Supervisor reads PO + lines for physical GRN attestation.");

        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/purchase-orders/{purchaseOrderId:guid}/receipts",
                ListPurchaseOrderReceipts)
            .WithName("ListPurchaseOrderReceipts")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("List GRN receipts linked to one purchase order.");

        app.MapPost(
                "/v1/supervisor/projects/{projectId:guid}/purchase-orders/{purchaseOrderId:guid}/receive-grn",
                ReceiveGrn)
            .WithName("ReceiveGoodsReceipt")
            .WithTags("ActiveProject-Supervisor")
            .WithSummary("Supervisor attests physical GRN (PM cannot impersonate gate receipt).");

        app.MapGet("/v1/projects/{projectId:guid}/materials/receipts", ListReceipts)
            .WithName("ListMaterialReceipts")
            .WithTags("ActiveProject-Shared")
            .WithSummary("List GRN receipts for a project.");

        app.MapGet(
                "/v1/projects/{projectId:guid}/materials/receipts/{receiptId:guid}",
                GetMaterialReceipt)
            .WithName("GetMaterialReceipt")
            .WithTags("ActiveProject-Shared")
            .WithSummary("Get one GRN receipt.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/materials/receipts/{receiptId:guid}/review-exception",
                ReviewGrnException)
            .WithName("ReviewGrnException")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM resolves a GRN quantity exception without rewriting physical attestation.");

        return app;
    }

    private static async Task<IResult> ListMaterialRequests(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return Unavailable();

        var items = await workspace.ListRequestsAsync(projectId, gate.Actor!, cancellationToken);
        return Results.Ok(items.Select(ToRequestSummary).ToList());
    }

    private static async Task<IResult> GetMaterialRequest(
        Guid projectId,
        Guid materialRequestId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return Unavailable();

        var item = await workspace.GetRequestAsync(
            projectId, materialRequestId, gate.Actor!, cancellationToken);
        return item is null ? Results.NotFound() : Results.Ok(ToRequestSummary(item));
    }

    private static async Task<IResult> CreateMaterialRequest(
        Guid projectId,
        MaterialRequestCreateRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.SiteSupervisor)
            return Forbidden("Only the assigned Site Supervisor may create material requests.");

        if (request is null)
            return BadRequest("Request body is required.");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return Unavailable();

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
            return ProcFailure(created.Error!);

        workspace.SaveRequest(created.Value!);
        return Results.Ok(ToRequestSummary(created.Value!));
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
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may review material requests.");

        if (request is null || string.IsNullOrWhiteSpace(request.Decision))
            return BadRequest("decision is required (Approve or Reject).");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return Unavailable();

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
            return BadRequest($"Unknown decision '{request.Decision}'. Use Approve or Reject.");
        }

        if (!reviewed.IsSuccess)
            return ProcFailure(reviewed.Error!);

        workspace.SaveRequest(reviewed.Value!);
        return Results.Ok(ToRequestSummary(reviewed.Value!));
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
            return Forbidden("Only the Contractor PM may list organisation vendors.");

        if (actorGate.Actor.OrganisationId is not Guid orgId)
            return Forbidden("PM organisation scope is required for vendor directory.");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return Unavailable();

        var vendors = await workspace.ListVendorsAsync(orgId, cancellationToken);
        var payload = vendors.Select(ToVendorSummary).ToList();

        // Explicit privacy: never leak phone/email/contact as UserId or login fields.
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
            return Forbidden("Only the Contractor PM may load organisation vendors.");

        if (actorGate.Actor.OrganisationId is not Guid orgId)
            return Forbidden("PM organisation scope is required for vendor directory.");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return Unavailable();

        var vendor = await workspace.GetVendorAsync(vendorId, cancellationToken);
        if (vendor is null || vendor.OrganisationId != orgId)
            return Results.NotFound();

        return Results.Ok(ToVendorSummary(vendor));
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
            return Forbidden("Only the Contractor PM may register organisation vendors.");

        if (actorGate.Actor.OrganisationId is not Guid orgId)
            return Forbidden("PM organisation scope is required for vendor directory.");

        if (request is null ||
            string.IsNullOrWhiteSpace(request.VendorName) ||
            string.IsNullOrWhiteSpace(request.Category) ||
            string.IsNullOrWhiteSpace(request.ContactPerson) ||
            string.IsNullOrWhiteSpace(request.Phone))
        {
            return BadRequest("vendorName, category, contactPerson, and phone are required.");
        }

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return Unavailable();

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
        return Results.Ok(ToVendorSummary(vendor));
    }

    private static async Task<IResult> ListSupervisorPurchaseOrders(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.SiteSupervisor)
            return Forbidden("Only the Site Supervisor may list supervisor PO views.");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return Unavailable();

        var items = await workspace.ListPurchaseOrdersAsync(projectId, gate.Actor, cancellationToken);
        // Amounts redacted for physical GRN prep (Supervisor must not use PM commercial totals).
        var payload = items.Select(po => ToPoSummary(po) with { TotalAmountMinorUnits = 0 }).ToList();
        return Results.Ok(payload);
    }

    private static async Task<IResult> ListPurchaseOrderReceipts(
        Guid projectId,
        Guid purchaseOrderId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return Unavailable();

        var po = await workspace.GetPurchaseOrderAsync(
            projectId, purchaseOrderId, gate.Actor!, cancellationToken);
        if (po is null)
            return Results.NotFound();

        var items = await workspace.ListReceiptsAsync(projectId, gate.Actor!, cancellationToken);
        var linked = items
            .Where(r => r.PurchaseOrderId == purchaseOrderId)
            .Select(ToReceiptSummaryPlaceholder)
            .ToList();
        return Results.Ok(linked);
    }

    private static ExternalVendorSummaryDto ToVendorSummary(ExternalVendorBehavior v) =>
        new(v.Id, v.OrganisationId, v.VendorName, v.Category, v.IsActive);

    private static async Task<IResult> GetContractorPurchaseOrder(
        Guid projectId,
        Guid purchaseOrderId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may load contractor PO summary.");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return Unavailable();

        var po = await workspace.GetPurchaseOrderAsync(
            projectId, purchaseOrderId, gate.Actor, cancellationToken);
        return po is null ? Results.NotFound() : Results.Ok(ToPoSummary(po));
    }

    private static async Task<IResult> ListPurchaseOrders(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role is not (ActorRole.ContractorPm or ActorRole.SiteSupervisor))
            return Forbidden("Only Contractor PM or Site Supervisor may list purchase orders.");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return Unavailable();

        var items = await workspace.ListPurchaseOrdersAsync(projectId, gate.Actor, cancellationToken);
        return Results.Ok(items.Select(ToPoSummary).ToList());
    }

    private static async Task<IResult> IssuePurchaseOrder(
        Guid projectId,
        PurchaseOrderIssueRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may issue external purchase orders.");

        if (request is null)
            return BadRequest("Request body is required.");

        if (gate.Actor.OrganisationId is not Guid orgId)
            return Forbidden("PM organisation scope is required to issue a PO.");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return Unavailable();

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
            return ProcFailure(issued.Error!);

        var result = issued.Value!;
        var line = new PurchaseOrderLineBehavior(
            Guid.NewGuid(),
            result.PurchaseOrder.Id,
            ItemCode: TruncateCode(materialRequest.MaterialName),
            ItemDescription: materialRequest.MaterialName,
            Unit: materialRequest.Unit,
            OrderedQty: materialRequest.RequestedQty);

        workspace.SavePurchaseOrder(result.PurchaseOrder, [line], result.MaterialRequest);
        return Results.Ok(ToPoSummary(result.PurchaseOrder));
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
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may transition purchase orders.");

        if (request is null || string.IsNullOrWhiteSpace(request.TargetStatus))
            return BadRequest("targetStatus and expectedRowVersion are required.");

        if (!Enum.TryParse<PurchaseOrderStatus>(request.TargetStatus, ignoreCase: true, out var target))
            return BadRequest($"Unknown PO status '{request.TargetStatus}'.");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return Unavailable();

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
            return ProcFailure(transitioned.Error!);

        var lines = await workspace.ListPoLinesAsync(purchaseOrderId, cancellationToken);
        workspace.SavePurchaseOrder(transitioned.Value!, lines, linked);
        return Results.Ok(ToPoSummary(transitioned.Value!));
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
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may close purchase orders.");

        if (request is null)
            return BadRequest("expectedRowVersion is required.");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return Unavailable();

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
            return ProcFailure(closed.Error!);

        var lines = await workspace.ListPoLinesAsync(purchaseOrderId, cancellationToken);
        workspace.SavePurchaseOrder(closed.Value!.Po, lines, closed.Value.Request);
        return Results.Ok(ToPoSummary(closed.Value.Po));
    }

    private static async Task<IResult> GetPurchaseOrderDetail(
        Guid projectId,
        Guid purchaseOrderId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.SiteSupervisor)
            return Forbidden("Only the assigned Site Supervisor may load PO detail for GRN.");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return Unavailable();

        var po = await workspace.GetPurchaseOrderAsync(
            projectId, purchaseOrderId, gate.Actor, cancellationToken);
        if (po is null)
            return Results.NotFound();

        var lines = await workspace.ListPoLinesAsync(purchaseOrderId, cancellationToken);
        return Results.Ok(new PurchaseOrderDetailDto(
            po.Id,
            po.ProjectId,
            po.MaterialRequestId,
            po.VendorId,
            po.PoNumber,
            po.TotalAmountMinorUnits,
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
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (request is null || request.Lines is null || request.Lines.Count == 0)
            return BadRequest("GRN body with at least one line is required.");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return Unavailable();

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
            return ProcFailure(attested.Error!);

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
        return Results.Ok(ToReceiptSummary(result.Receipt, result.HasQuantityException));
    }

    private static async Task<IResult> ListReceipts(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return Unavailable();

        var items = await workspace.ListReceiptsAsync(projectId, gate.Actor!, cancellationToken);
        return Results.Ok(items.Select(r => ToReceiptSummaryPlaceholder(r)));
    }

    private static async Task<IResult> GetMaterialReceipt(
        Guid projectId,
        Guid receiptId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return Unavailable();

        var receipt = await workspace.GetReceiptAsync(
            projectId, receiptId, gate.Actor!, cancellationToken);
        return receipt is null
            ? Results.NotFound()
            : Results.Ok(ToReceiptSummaryPlaceholder(receipt));
    }

    private static MaterialReceiptSummaryDto ToReceiptSummaryPlaceholder(MaterialReceiptBehavior r) =>
        ToReceiptSummary(r, HasQuantityException: r.ReviewStatus == GrnReviewStatus.ExceptionPending);

    private static async Task<IResult> ReviewGrnException(
        Guid projectId,
        Guid receiptId,
        GrnExceptionReviewRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may resolve GRN quantity exceptions.");

        if (request is null)
            return BadRequest("resolutionNote is required.");

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return Unavailable();

        var receipt = await workspace.GetReceiptAsync(projectId, receiptId, gate.Actor, cancellationToken);
        if (receipt is null)
            return Results.NotFound();

        var resolved = GoodsReceiptService.ResolveExceptionByPm(
            gate.Actor, receipt, request.ResolutionNote);
        if (!resolved.IsSuccess)
            return ProcFailure(resolved.Error!);

        var next = resolved.Value!;
        // Physical attestor must remain the Supervisor who recorded the GRN.
        if (next.GateKeeperSupervisorUserId != receipt.GateKeeperSupervisorUserId)
        {
            return Results.Json(
                new
                {
                    title = "Procurement mutation rejected",
                    status = StatusCodes.Status409Conflict,
                    code = ProcurementErrorCode.PmCannotAttestPhysical,
                    detail = "PM resolve must not rewrite the physical GRN attestor."
                },
                statusCode: StatusCodes.Status409Conflict);
        }

        workspace.SaveReceipt(next);
        return Results.Ok(ToReceiptSummary(next, HasQuantityException: false));
    }

    private static MaterialRequestSummaryDto ToRequestSummary(MaterialRequestBehavior r) =>
        new(r.Id, r.ProjectId, r.MaterialName, r.RequestedQty, r.Unit, r.Status.ToString());

    private static PurchaseOrderSummaryDto ToPoSummary(ExternalPurchaseOrderBehavior po) =>
        new(
            po.Id,
            po.ProjectId,
            po.MaterialRequestId,
            po.VendorId,
            po.PoNumber,
            po.TotalAmountMinorUnits,
            po.Status.ToString(),
            po.ExpectedDeliveryDate,
            po.RowVersion);

    private static MaterialReceiptSummaryDto ToReceiptSummary(
        MaterialReceiptBehavior receipt,
        bool HasQuantityException) =>
        new(
            receipt.Id,
            receipt.ProjectId,
            receipt.PurchaseOrderId,
            receipt.GrnNumber,
            receipt.ReceivedDate,
            receipt.ConditionStatus.ToString(),
            receipt.ReviewStatus.ToString(),
            HasQuantityException,
            receipt.GateKeeperSupervisorUserId,
            receipt.PublishedToOwner);

    private static string TruncateCode(string materialName)
    {
        var alnum = new string(materialName.Where(char.IsLetterOrDigit).Take(12).ToArray());
        return string.IsNullOrWhiteSpace(alnum) ? "ITEM" : alnum.ToUpperInvariant();
    }

    private static async Task<(ActorContext? Actor, IResult? Error)> ResolveAssigned(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        Guid projectId,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return (null, gate.Error);

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor!, cancellationToken);
        if (snapshot is null)
            return (null, Results.NotFound());

        return (gate.Actor, null);
    }

    private static IResult ProcFailure(ProcurementError error)
    {
        var status = error.Code switch
        {
            ProcurementErrorCode.ActorNotInScope => StatusCodes.Status403Forbidden,
            ProcurementErrorCode.PmCannotAttestPhysical => StatusCodes.Status403Forbidden,
            ProcurementErrorCode.SupplierLoginDenied => StatusCodes.Status403Forbidden,
            ProcurementErrorCode.InvalidRequestState => StatusCodes.Status409Conflict,
            ProcurementErrorCode.InvalidPoState => StatusCodes.Status409Conflict,
            ProcurementErrorCode.InvalidGrn => StatusCodes.Status409Conflict,
            ProcurementErrorCode.StaleRevision => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };

        return Results.Json(
            new
            {
                title = "Procurement mutation rejected",
                status,
                code = error.Code,
                detail = error.Message
            },
            statusCode: status);
    }

    private static IResult Forbidden(string detail) =>
        Results.Json(
            new { title = "Forbidden", status = StatusCodes.Status403Forbidden, detail },
            statusCode: StatusCodes.Status403Forbidden);

    private static IResult BadRequest(string detail) =>
        Results.Json(
            new { title = "Bad Request", status = StatusCodes.Status400BadRequest, detail },
            statusCode: StatusCodes.Status400BadRequest);

    private static IResult Unavailable() =>
        Results.Json(
            new
            {
                title = "Service Unavailable",
                status = StatusCodes.Status503ServiceUnavailable,
                detail = "Enable BuildZync:EnableSyntheticFixtures in Development/Testing."
            },
            statusCode: StatusCodes.Status503ServiceUnavailable);
}
