using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.DecisionsVariations;
using BuildZync.Contracts.Modules.DecisionsVariations;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.DecisionsVariations;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Project Owner Active Project variation creation and approval endpoints.
/// </summary>
public static class OwnerVariationEndpoints
{
    public static IEndpointRouteBuilder MapOwnerVariationEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/variations",
                CreateVariation)
            .WithName("CreateOwnerVariation")
            .WithTags(ActiveProjectRoleTags.Owner)
            .WithSummary("Owner creates a variation draft.");

        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/variations/{variationId:guid}/approve",
                ApproveVariation)
            .WithName("ApproveVariation")
            .WithTags(ActiveProjectRoleTags.Owner)
            .WithSummary("Owner approves an exact proposal version.");

        return app;
    }

    private static Task<IResult> CreateVariation(
        Guid projectId,
        VariationCreateRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        VariationProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken) =>
        ActiveProjectVariationSharedEndpoints.CreateVariationAsync(
            projectId, request, httpContext, actorFactory, projection, services, cancellationToken);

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
        var ctx = await ActiveProjectVariationSharedEndpoints.ResolveVariationAsync(
            httpContext, actorFactory, services, projectId, variationId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (ctx.Actor!.Role != ActorRole.ProjectOwner)
            return ActiveProjectHttpHelpers.Forbidden("Only the Project Owner may approve variations.");

        if (request is null || request.ExpectedProposalVersion is null)
            return ActiveProjectHttpHelpers.BadRequest("expectedRowVersion and expectedProposalVersion are required.");

        var approved = VariationService.OwnerApprove(
            ctx.Actor,
            ctx.Variation!,
            request.ExpectedProposalVersion.Value,
            request.ExpectedRowVersion,
            DateTimeOffset.UtcNow);
        if (!approved.IsSuccess)
            return ActiveProjectVariationSharedEndpoints.VarFailure(approved.Error!);

        ctx.Workspace!.Save(approved.Value!);
        return Results.Ok(projection.Project(approved.Value!));
    }
}
