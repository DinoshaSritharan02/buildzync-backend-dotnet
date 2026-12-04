using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.DecisionsVariations;
using BuildZync.Contracts.Modules.DecisionsVariations;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.DecisionsVariations;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Shared Active Project variation reads, breakdown projection, Owner reject on /v1/projects/{id},
/// and variation resolution helpers.
/// </summary>
public static class ActiveProjectVariationSharedEndpoints
{
    public static IEndpointRouteBuilder MapSharedVariationEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/projects/{projectId:guid}/variations", ListVariations)
            .WithName("ListVariations")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("List project variations.");

        app.MapGet(
                "/v1/projects/{projectId:guid}/variations/{variationId:guid}",
                GetVariation)
            .WithName("GetVariation")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Get one project variation.");

        app.MapPost(
                "/v1/projects/{projectId:guid}/variations/{variationId:guid}/reject",
                RejectVariation)
            .WithName("RejectVariation")
            .WithTags(ActiveProjectRoleTags.Owner)
            .WithSummary("Owner rejects a PendingReview variation (reason required).");

        app.MapGet(
                "/v1/projects/{projectId:guid}/variations/{variationId:guid}/breakdown",
                GetVariationBreakdown)
            .WithName("GetVariationBreakdown")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Itemised material and labour breakdown backing variation valuation.");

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
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        var workspace = services.GetService<IVariationWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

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
        var ctx = await ResolveVariationAsync(
            httpContext, actorFactory, services, projectId, variationId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        return Results.Ok(projection.Project(ctx.Variation!));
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
        var ctx = await ResolveVariationAsync(
            httpContext, actorFactory, services, projectId, variationId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (ctx.Actor!.Role != ActorRole.ProjectOwner)
            return ActiveProjectHttpHelpers.Forbidden("Only the Project Owner may reject variations.");

        if (request is null || request.ExpectedProposalVersion is null)
            return ActiveProjectHttpHelpers.BadRequest("expectedRowVersion, expectedProposalVersion and rejectionReason are required.");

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

    private static async Task<IResult> GetVariationBreakdown(
        Guid projectId,
        Guid variationId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ResolveVariationAsync(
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

    internal static Task<IResult> CreateVariationAsync(
        Guid projectId,
        VariationCreateRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        VariationProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken) =>
        CreateVariationCoreAsync(
            projectId,
            () => Task.FromResult<(VariationCreateRequest? Value, IResult? Error)>((request, null)),
            httpContext,
            actorFactory,
            projection,
            services,
            cancellationToken);

    internal static Task<IResult> CreateVariationFromRequestBodyAsync(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        VariationProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken) =>
        CreateVariationCoreAsync(
            projectId,
            () => ActiveProjectHttpHelpers.ReadJsonAsync<VariationCreateRequest>(httpContext.Request, cancellationToken),
            httpContext,
            actorFactory,
            projection,
            services,
            cancellationToken);

    private static async Task<IResult> CreateVariationCoreAsync(
        Guid projectId,
        Func<Task<(VariationCreateRequest? Value, IResult? Error)>> readRequestAsync,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        VariationProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        var (request, readError) = await readRequestAsync();
        if (readError is not null)
            return readError;

        if (request is null)
            return ActiveProjectHttpHelpers.BadRequest("Request body is required.");

        var workspace = services.GetService<IVariationWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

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

    internal static async Task<(
        ActorContext? Actor,
        VariationRequest? Variation,
        IVariationWorkspace? Workspace,
        IResult? Error)> ResolveVariationAsync(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        Guid projectId,
        Guid variationId,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return (null, null, null, gate.Error);

        var workspace = services.GetService<IVariationWorkspace>();
        if (workspace is null)
            return (null, null, null, ActiveProjectHttpHelpers.Unavailable());

        var variation = await workspace.GetAsync(projectId, variationId, gate.Actor!, cancellationToken);
        if (variation is null)
            return (null, null, null, Results.NotFound());

        return (gate.Actor, variation, workspace, null);
    }

    internal static IResult VarFailure(DecisionsVariationsError error)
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

        return ActiveProjectHttpHelpers.DomainError(
            "Variation mutation rejected",
            status,
            error.Code.ToString(),
            error.Message);
    }
}
