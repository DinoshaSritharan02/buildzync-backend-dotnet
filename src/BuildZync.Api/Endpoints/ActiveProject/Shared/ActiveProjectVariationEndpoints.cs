using System.Globalization;
using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.DecisionsVariations;
using BuildZync.Contracts.Common;
using BuildZync.Contracts.Modules.DecisionsVariations;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.DecisionsVariations;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Batch-8 variation HTTP: draft → PM propose → exact-version Owner decision.
/// </summary>
public static class ActiveProjectVariationEndpoints
{
    public static IEndpointRouteBuilder MapActiveProjectVariationEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/projects/{projectId:guid}/variations", ListVariations)
            .WithName("ListVariations")
            .WithTags("ActiveProject-Shared")
            .WithSummary("List project variations.");

        app.MapGet(
                "/v1/projects/{projectId:guid}/variations/{variationId:guid}",
                GetVariation)
            .WithName("GetVariation")
            .WithTags("ActiveProject-Shared")
            .WithSummary("Get one project variation.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/variations",
                CreateVariation)
            .WithName("CreateContractorVariation")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM creates a variation draft.");

        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/variations",
                CreateVariation)
            .WithName("CreateOwnerVariation")
            .WithTags("ActiveProject-Owner")
            .WithSummary("Owner creates a variation draft.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/variations/{variationId:guid}/submit",
                ProposeVariation)
            .WithName("SubmitVariation")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM proposes a Draft variation to Owner (locks proposal version).");

        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/variations/{variationId:guid}/approve",
                ApproveVariation)
            .WithName("ApproveVariation")
            .WithTags("ActiveProject-Owner")
            .WithSummary("Owner approves an exact proposal version.");

        app.MapPost(
                "/v1/projects/{projectId:guid}/variations/{variationId:guid}/reject",
                RejectVariation)
            .WithName("RejectVariation")
            .WithTags("ActiveProject-Shared")
            .WithSummary("Owner rejects a PendingReview variation (reason required).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/variations/{variationId:guid}/apply-baseline",
                ApplyVariationBaseline)
            .WithName("ApplyVariationBaseline")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM applies an Owner-approved variation to the contract baseline once.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/variations/{variationId:guid}/record-implementation",
                ApplyVariationBaseline)
            .WithName("RecordVariationImplementation")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("Record implementation after dual approval (register synonym of apply-baseline).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/variations/{variationId:guid}/approve",
                ApplyVariationBaseline)
            .WithName("ApproveContractorVariation")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM countersign / baseline apply (register synonym of apply-baseline).");

        app.MapGet(
                "/v1/projects/{projectId:guid}/variations/{variationId:guid}/breakdown",
                GetVariationBreakdown)
            .WithName("GetVariationBreakdown")
            .WithTags("ActiveProject-Shared")
            .WithSummary("Itemised material and labour breakdown backing variation valuation.");

        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/contract-adjustments",
                ListContractAdjustments)
            .WithName("ListContractAdjustments")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM lists append-only contract baseline adjustments for the project.");

        return app;
    }

    private static async Task<IResult> ListVariations(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        VariationProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        var workspace = services.GetService<IVariationWorkspace>();
        if (workspace is null)
            return Unavailable();

        var items = await workspace.ListAsync(projectId, gate.Actor!, cancellationToken);
        return Results.Ok(items.Select(projection.Project).ToList());
    }

    private static async Task<IResult> GetVariation(
        Guid projectId,
        Guid variationId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        VariationProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ResolveVariation(
            httpContext, actorFactory, services, projectId, variationId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        return Results.Ok(projection.Project(ctx.Variation!));
    }

    private static async Task<IResult> CreateVariation(
        Guid projectId,
        VariationCreateRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        VariationProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (request is null)
            return BadRequest("Request body is required.");

        var workspace = services.GetService<IVariationWorkspace>();
        if (workspace is null)
            return Unavailable();

        var created = VariationService.CreateDraft(
            gate.Actor!,
            projectId,
            request.RequestCode,
            request.Title,
            request.Description,
            request.CostImpactMinorUnits,
            request.TimeImpactDays,
            DateTimeOffset.UtcNow);

        if (!created.IsSuccess)
            return VarFailure(created.Error!);

        workspace.Save(created.Value!);
        return Results.Ok(projection.Project(created.Value!));
    }

    private static async Task<IResult> ProposeVariation(
        Guid projectId,
        Guid variationId,
        VariationVersionedRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        VariationProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ResolveVariation(
            httpContext, actorFactory, services, projectId, variationId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (ctx.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may propose variations to Owner.");

        if (request is null)
            return BadRequest("expectedRowVersion is required.");

        var proposed = VariationService.ProposeToOwner(
            ctx.Actor, ctx.Variation!, request.ExpectedRowVersion, DateTimeOffset.UtcNow);
        if (!proposed.IsSuccess)
            return VarFailure(proposed.Error!);

        ctx.Workspace!.Save(proposed.Value!);
        return Results.Ok(projection.Project(proposed.Value!));
    }

    private static async Task<IResult> ApproveVariation(
        Guid projectId,
        Guid variationId,
        VariationVersionedRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        VariationProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ResolveVariation(
            httpContext, actorFactory, services, projectId, variationId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (ctx.Actor!.Role != ActorRole.ProjectOwner)
            return Forbidden("Only the Project Owner may approve variations.");

        if (request is null || request.ExpectedProposalVersion is null)
            return BadRequest("expectedRowVersion and expectedProposalVersion are required.");

        var approved = VariationService.OwnerApprove(
            ctx.Actor,
            ctx.Variation!,
            request.ExpectedProposalVersion.Value,
            request.ExpectedRowVersion,
            DateTimeOffset.UtcNow);
        if (!approved.IsSuccess)
            return VarFailure(approved.Error!);

        ctx.Workspace!.Save(approved.Value!);
        return Results.Ok(projection.Project(approved.Value!));
    }

    private static async Task<IResult> RejectVariation(
        Guid projectId,
        Guid variationId,
        VariationVersionedRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        VariationProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ResolveVariation(
            httpContext, actorFactory, services, projectId, variationId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (ctx.Actor!.Role != ActorRole.ProjectOwner)
            return Forbidden("Only the Project Owner may reject variations.");

        if (request is null || request.ExpectedProposalVersion is null)
            return BadRequest("expectedRowVersion, expectedProposalVersion and rejectionReason are required.");

        var rejected = VariationService.OwnerReject(
            ctx.Actor,
            ctx.Variation!,
            request.ExpectedProposalVersion.Value,
            request.RejectionReason ?? string.Empty,
            request.ExpectedRowVersion,
            DateTimeOffset.UtcNow);
        if (!rejected.IsSuccess)
            return VarFailure(rejected.Error!);

        ctx.Workspace!.Save(rejected.Value!);
        return Results.Ok(projection.Project(rejected.Value!));
    }

    private static async Task<IResult> ApplyVariationBaseline(
        Guid projectId,
        Guid variationId,
        VariationBaselineApplyRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ResolveVariation(
            httpContext, actorFactory, services, projectId, variationId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (ctx.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may apply an approved variation to baseline.");

        if (request is null || request.AgreementId == Guid.Empty)
            return BadRequest("agreementId and expectedRowVersion are required.");

        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, ctx.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var currentValue = 0L;
        if (snapshot.ContractValue?.AmountMinorUnits is { Length: > 0 } raw &&
            long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            currentValue = parsed;
        }

        var existing = await ctx.Workspace!.ListAdjustmentsAsync(projectId, cancellationToken);
        var applied = VariationService.ApplyToBaseline(
            ctx.Actor,
            ctx.Variation!,
            request.AgreementId,
            currentValue,
            existing,
            request.ExpectedRowVersion,
            DateTimeOffset.UtcNow);

        if (!applied.IsSuccess)
            return VarFailure(applied.Error!);

        ctx.Workspace.Save(applied.Value!.Variation);
        ctx.Workspace.SaveAdjustment(applied.Value.Adjustment);

        return Results.Ok(new VariationBaselineApplyReceiptDto(
            applied.Value.Variation.Id,
            applied.Value.Variation.ProjectId,
            applied.Value.Adjustment.Id,
            "AppliedToBaseline",
            MoneyAmountDto.Lkr(applied.Value.PreviousContractValueMinorUnits),
            MoneyAmountDto.Lkr(applied.Value.NewContractValueMinorUnits),
            applied.Value.Variation.RowVersion));
    }

    private static async Task<IResult> GetVariationBreakdown(
        Guid projectId,
        Guid variationId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ResolveVariation(
            httpContext, actorFactory, services, projectId, variationId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        var variation = ctx.Variation!;
        return Results.Ok(new VariationBreakdownDto(
            variation.Id,
            variation.ProjectId,
            variation.RequestCode,
            variation.CostImpactMinorUnits,
            variation.TimeImpactDays,
            variation.Lines.Select(l => new VariationBreakdownLineDto(
                l.Id,
                l.LineCode,
                l.ItemDescription,
                l.Qty,
                l.Unit,
                l.UnitRateMinorUnits,
                l.AmountMinorUnits)).ToList()));
    }

    private static async Task<IResult> ListContractAdjustments(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may list contract adjustments.");

        var workspace = services.GetService<IVariationWorkspace>();
        if (workspace is null)
            return Unavailable();

        var items = await workspace.ListAdjustmentsAsync(projectId, cancellationToken);
        var payload = items.Select(a => new ContractAdjustmentDto(
            a.Id,
            a.ProjectId,
            a.AgreementId,
            a.SourceType.ToString(),
            a.SourceId,
            a.AmountMinorUnits,
            a.PostedByUserId,
            a.ApprovedByOwnerUserId,
            a.PostedAt)).ToList();
        return Results.Ok(payload);
    }

    private static async Task<(
        ActorContext? Actor,
        VariationRequest? Variation,
        IVariationWorkspace? Workspace,
        IResult? Error)> ResolveVariation(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        Guid projectId,
        Guid variationId,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return (null, null, null, gate.Error);

        var workspace = services.GetService<IVariationWorkspace>();
        if (workspace is null)
            return (null, null, null, Unavailable());

        var variation = await workspace.GetAsync(projectId, variationId, gate.Actor!, cancellationToken);
        if (variation is null)
            return (null, null, null, Results.NotFound());

        return (gate.Actor, variation, workspace, null);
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

    private static IResult VarFailure(DecisionsVariationsError error)
    {
        var status = error.Code switch
        {
            DecisionsVariationsErrorCode.ActorNotInScope => StatusCodes.Status403Forbidden,
            DecisionsVariationsErrorCode.UnauthorizedApproval => StatusCodes.Status403Forbidden,
            DecisionsVariationsErrorCode.InvalidState => StatusCodes.Status409Conflict,
            DecisionsVariationsErrorCode.StaleVersion => StatusCodes.Status409Conflict,
            DecisionsVariationsErrorCode.DuplicateBaselinePost => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };

        return Results.Json(
            new
            {
                title = "Variation mutation rejected",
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
