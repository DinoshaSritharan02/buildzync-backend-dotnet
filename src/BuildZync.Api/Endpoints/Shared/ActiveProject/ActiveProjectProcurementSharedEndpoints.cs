using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.Procurement;
using BuildZync.Domain.Modules.Procurement;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Shared Active Project material request and GRN receipt reads, plus shared procurement DTO/error helpers.
/// Vendors are external directory records only (no supplier portal / login).
/// </summary>
public static class ActiveProjectProcurementSharedEndpoints
{
    public static IEndpointRouteBuilder MapSharedProcurementEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/projects/{projectId:guid}/materials/requests", ListMaterialRequests)
            .WithName("ListMaterialRequests")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("List material requests for a project (assigned actors only).");

        app.MapGet(
                "/v1/projects/{projectId:guid}/materials/requests/{materialRequestId:guid}",
                GetMaterialRequest)
            .WithName("GetMaterialRequest")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Get one material request.");

        app.MapGet("/v1/projects/{projectId:guid}/materials/receipts", ListReceipts)
            .WithName("ListMaterialReceipts")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("List GRN receipts for a project.");

        app.MapGet(
                "/v1/projects/{projectId:guid}/materials/receipts/{receiptId:guid}",
                GetMaterialReceipt)
            .WithName("GetMaterialReceipt")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Get one GRN receipt.");

        return app;
    }

    private static async Task<IResult> ListMaterialRequests(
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

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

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
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var item = await workspace.GetRequestAsync(
            projectId, materialRequestId, gate.Actor!, cancellationToken);
        return item is null ? Results.NotFound() : Results.Ok(ToRequestSummary(item));
    }

    private static async Task<IResult> ListReceipts(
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

        var workspace = services.GetService<IProcurementWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var items = await workspace.ListReceiptsAsync(projectId, gate.Actor!, cancellationToken);
        return Results.Ok(items.Select(ToReceiptSummaryPlaceholder));
    }

    private static async Task<IResult> GetMaterialReceipt(
        Guid projectId,
        Guid receiptId,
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

        var receipt = await workspace.GetReceiptAsync(
            projectId, receiptId, gate.Actor!, cancellationToken);
        return receipt is null
            ? Results.NotFound()
            : Results.Ok(ToReceiptSummaryPlaceholder(receipt));
    }

    internal static MaterialRequestSummaryDto ToRequestSummary(MaterialRequestBehavior r) =>
        new(r.Id, r.ProjectId, r.MaterialName, r.RequestedQty, r.Unit, r.Status.ToString());

    internal static ExternalVendorSummaryDto ToVendorSummary(ExternalVendorBehavior v) =>
        new(v.Id, v.OrganisationId, v.VendorName, v.Category, v.IsActive);

    internal static PurchaseOrderSummaryDto ToPoSummary(ExternalPurchaseOrderBehavior po) =>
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

    internal static MaterialReceiptSummaryDto ToReceiptSummary(
        MaterialReceiptBehavior receipt,
        bool hasQuantityException) =>
        new(
            receipt.Id,
            receipt.ProjectId,
            receipt.PurchaseOrderId,
            receipt.GrnNumber,
            receipt.ReceivedDate,
            receipt.ConditionStatus.ToString(),
            receipt.ReviewStatus.ToString(),
            hasQuantityException,
            receipt.GateKeeperSupervisorUserId,
            receipt.PublishedToOwner);

    internal static MaterialReceiptSummaryDto ToReceiptSummaryPlaceholder(MaterialReceiptBehavior r) =>
        ToReceiptSummary(r, hasQuantityException: r.ReviewStatus == GrnReviewStatus.ExceptionPending);

    internal static string TruncateCode(string materialName)
    {
        var alnum = new string(materialName.Where(char.IsLetterOrDigit).Take(12).ToArray());
        return string.IsNullOrWhiteSpace(alnum) ? "ITEM" : alnum.ToUpperInvariant();
    }

    internal static IResult ProcFailure(ProcurementError error)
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

        return ActiveProjectHttpHelpers.DomainError(
            "Procurement mutation rejected",
            status,
            error.Code.ToString(),
            error.Message);
    }
}
