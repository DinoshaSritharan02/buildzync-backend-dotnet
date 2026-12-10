using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.HandoverReviews;
using BuildZync.Contracts.Modules.HandoverReviews;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.HandoverReviews;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Shared Active Project handover package reads and handover resolution/DTO/error helpers.
/// </summary>
public static class ActiveProjectHandoverSharedEndpoints
{
    public static IEndpointRouteBuilder MapSharedHandoverEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/projects/{projectId:guid}/handover", ListHandovers)
            .WithName("ListHandoverPackages")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("List handover packages; Owner sees published only (no ObjectKeys).");

        app.MapGet(
                "/v1/projects/{projectId:guid}/handover/{handoverId:guid}",
                GetHandover)
            .WithName("GetHandoverPackage")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Get one handover package; Owner sees published only (no ObjectKeys).");

        return app;
    }

    private static async Task<IResult> ListHandovers(
        Guid projectId,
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

        var workspace = services.GetService<IHandoverWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var packages = await workspace.ListAsync(projectId, gate.Actor!, cancellationToken);

        if (gate.Actor!.Role == ActorRole.ProjectOwner)
        {
            var published = packages
                .Select(p => ownerPolicy.Project(gate.Actor, p))
                .Where(dto => dto is not null)
                .Select(dto => dto!)
                .ToList();
            return Results.Ok(published);
        }

        var summaries = packages.Select(ToSummary).ToList();
        return Results.Ok(summaries);
    }

    private static async Task<IResult> GetHandover(
        Guid projectId,
        Guid handoverId,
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

        var workspace = services.GetService<IHandoverWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var package = await workspace.GetAsync(projectId, handoverId, gate.Actor!, cancellationToken);
        if (package is null)
            return Results.NotFound();

        if (gate.Actor!.Role == ActorRole.ProjectOwner)
        {
            var dto = ownerPolicy.Project(gate.Actor, package);
            return dto is null ? Results.NotFound() : Results.Ok(dto);
        }

        return Results.Ok(ToSummary(package));
    }

    internal static HandoverPackageSummaryDto ToSummary(DigitalHandover package) =>
        new(
            package.Id,
            package.ProjectId,
            package.Status.ToString(),
            package.PackageVersion,
            PublishedToOwner: package.SubmittedAt is not null &&
                              package.Status is not (HandoverStatus.Draft or HandoverStatus.ReturnedForRectification));

    internal static async Task<(
        ActorContext? Actor,
        DigitalHandover? Package,
        IHandoverWorkspace? Workspace,
        IResult? Error)> ResolvePmPackageAsync(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        Guid projectId,
        Guid handoverId,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return (null, null, null, gate.Error);

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return (null, null, null, ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may mutate handover drafts."));

        var workspace = services.GetService<IHandoverWorkspace>();
        if (workspace is null)
            return (null, null, null, ActiveProjectHttpHelpers.Unavailable());

        var package = await workspace.GetAsync(projectId, handoverId, gate.Actor, cancellationToken);
        if (package is null)
            return (null, null, null, Results.NotFound());

        return (gate.Actor, package, workspace, null);
    }

    internal static async Task<(
        ActorContext? Actor,
        DigitalHandover? Package,
        IHandoverWorkspace? Workspace,
        IResult? Error)> ResolveOwnerSubmittedAsync(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        Guid projectId,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return (null, null, null, gate.Error);

        if (gate.Actor!.Role != ActorRole.ProjectOwner)
            return (null, null, null, ActiveProjectHttpHelpers.Forbidden("Only the Project Owner may accept/return handover."));

        var workspace = services.GetService<IHandoverWorkspace>();
        if (workspace is null)
            return (null, null, null, ActiveProjectHttpHelpers.Unavailable());

        var packages = await workspace.ListAsync(projectId, gate.Actor, cancellationToken);
        var submitted = packages
            .Where(p => p.Status == HandoverStatus.SubmittedToOwner)
            .OrderByDescending(p => p.SubmittedAt)
            .FirstOrDefault();

        if (submitted is null)
            return (null, null, null, Results.NotFound());

        return (gate.Actor, submitted, workspace, null);
    }

    internal static IResult HndFailure(HandoverError error)
    {
        var status = error.Code switch
        {
            HandoverErrorCode.ActorNotInScope => StatusCodes.Status403Forbidden,
            HandoverErrorCode.PrivateDocumentDenied => StatusCodes.Status403Forbidden,
            HandoverErrorCode.InvalidState => StatusCodes.Status409Conflict,
            HandoverErrorCode.UploadNotPublish => StatusCodes.Status409Conflict,
            HandoverErrorCode.ChecklistIncomplete => StatusCodes.Status409Conflict,
            HandoverErrorCode.FinalRevisionImmutable => StatusCodes.Status409Conflict,
            HandoverErrorCode.PrematureComplete => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };

        return ActiveProjectHttpHelpers.DomainError(
            "Handover mutation rejected",
            status,
            error.Code.ToString(),
            error.Message);
    }
}
