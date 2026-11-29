using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.HandoverReviews;
using BuildZync.Contracts.Modules.HandoverReviews;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.HandoverReviews;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Project Owner Active Project handover acknowledgement and return endpoints.
/// </summary>
public static class OwnerHandoverEndpoints
{
    public static IEndpointRouteBuilder MapOwnerHandoverEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/handover/return",
                ReturnHandover)
            .WithName("ReturnHandover")
            .WithTags(ActiveProjectRoleTags.Owner)
            .WithSummary("Owner returns the current SubmittedToOwner package (reason required).");

        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/handover/accept",
                AcceptHandover)
            .WithName("AcceptHandover")
            .WithTags(ActiveProjectRoleTags.Owner)
            .WithSummary("Owner acknowledges/accepts the current SubmittedToOwner package.");

        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/handover/{handoverId:guid}/respond",
                RespondHandover)
            .WithName("RespondHandover")
            .WithTags(ActiveProjectRoleTags.Owner)
            .WithSummary("Owner accept or return of a published handover (return reason mandatory on Return).");

        return app;
    }

    private static async Task<IResult> ReturnHandover(
        Guid projectId,
        HandoverReturnRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ActiveProjectHandoverSharedEndpoints.ResolveOwnerSubmittedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (request is null)
            return ActiveProjectHttpHelpers.BadRequest("returnReason is required.");

        var returned = HandoverService.OwnerReturn(
            ctx.Actor!, ctx.Package!, request.ReturnReason, DateTimeOffset.UtcNow);
        if (!returned.IsSuccess)
            return ActiveProjectHandoverSharedEndpoints.HndFailure(returned.Error!);

        ctx.Workspace!.Save(returned.Value!.Package);
        return Results.Ok(ActiveProjectHandoverSharedEndpoints.ToSummary(returned.Value.Package));
    }

    private static async Task<IResult> AcceptHandover(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        OwnerPublishedHandoverProjectionPolicy ownerPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ActiveProjectHandoverSharedEndpoints.ResolveOwnerSubmittedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        var accepted = HandoverService.OwnerAcknowledge(
            ctx.Actor!, ctx.Package!, DateTimeOffset.UtcNow);
        if (!accepted.IsSuccess)
            return ActiveProjectHandoverSharedEndpoints.HndFailure(accepted.Error!);

        ctx.Workspace!.Save(accepted.Value!.Package);
        return Results.Ok(ownerPolicy.Project(ctx.Actor!, accepted.Value.Package));
    }

    private static async Task<IResult> RespondHandover(
        Guid projectId,
        Guid handoverId,
        HandoverRespondRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        OwnerPublishedHandoverProjectionPolicy ownerPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ProjectOwner)
            return ActiveProjectHttpHelpers.Forbidden("Only the Project Owner may respond to handover.");

        if (request is null || string.IsNullOrWhiteSpace(request.Decision))
            return ActiveProjectHttpHelpers.BadRequest("decision is required (Accept or Return).");

        var workspace = services.GetService<IHandoverWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var package = await workspace.GetAsync(projectId, handoverId, gate.Actor, cancellationToken);
        if (package is null || package.Status != HandoverStatus.SubmittedToOwner)
            return Results.NotFound();

        var decision = request.Decision.Trim();
        if (decision.Equals("Accept", StringComparison.OrdinalIgnoreCase) ||
            decision.Equals("Acknowledge", StringComparison.OrdinalIgnoreCase))
        {
            var accepted = HandoverService.OwnerAcknowledge(
                gate.Actor, package, DateTimeOffset.UtcNow);
            if (!accepted.IsSuccess)
                return ActiveProjectHandoverSharedEndpoints.HndFailure(accepted.Error!);

            workspace.Save(accepted.Value!.Package);
            return Results.Ok(ownerPolicy.Project(gate.Actor, accepted.Value.Package));
        }

        if (decision.Equals("Return", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(request.ReturnReason))
                return ActiveProjectHttpHelpers.BadRequest("returnReason is required when decision is Return.");

            var returned = HandoverService.OwnerReturn(
                gate.Actor, package, request.ReturnReason, DateTimeOffset.UtcNow);
            if (!returned.IsSuccess)
                return ActiveProjectHandoverSharedEndpoints.HndFailure(returned.Error!);

            workspace.Save(returned.Value!.Package);
            return Results.Ok(ActiveProjectHandoverSharedEndpoints.ToSummary(returned.Value.Package));
        }

        return ActiveProjectHttpHelpers.BadRequest("decision must be Accept or Return.");
    }
}
