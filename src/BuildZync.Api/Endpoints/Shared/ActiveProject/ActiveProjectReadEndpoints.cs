using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.ActiveProject;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// First Dev2 Active Project read endpoints backed by <see cref="IActiveProjectReadClient"/>.
/// Actor resolution uses synthetic fixture headers only when fixtures are explicitly enabled
/// (Development/Testing). Production returns 401 until Dev1 session bearer wiring lands.
/// </summary>
public static class ActiveProjectReadEndpoints
{
    public const string SyntheticUserIdHeader = "X-BuildZync-Synthetic-UserId";

    public static IEndpointRouteBuilder MapActiveProjectReadEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/active/projects/{projectId:guid}", GetActiveSnapshot)
            .WithName("GetActiveProjectSnapshot")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Read Active Project snapshot for an authorised project member (synthetic-fixture auth until session wiring).")
            .Produces<ActiveProjectSnapshotDto>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status503ServiceUnavailable);

        app.MapGet("/v1/projects/{projectId:guid}/milestones", GetProjectMilestones)
            .WithName("GetProjectMilestones")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("List project milestones (API v2.4 register path; provisional ActiveMilestoneSummaryDto until MilestoneDetailItem freezes).")
            .Produces<IReadOnlyList<ActiveMilestoneSummaryDto>>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status503ServiceUnavailable);

        return app;
    }

    private static async Task<IResult> GetActiveSnapshot(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor!, cancellationToken);
        return snapshot is null
            ? Results.NotFound()
            : Results.Ok(snapshot);
    }

    private static async Task<IResult> GetProjectMilestones(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor!, cancellationToken);
        return snapshot is null
            ? Results.NotFound()
            : Results.Ok(snapshot.Milestones);
    }
}
