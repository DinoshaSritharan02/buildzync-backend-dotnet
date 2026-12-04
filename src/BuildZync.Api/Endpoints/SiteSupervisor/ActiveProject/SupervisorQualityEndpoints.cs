using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.PlanningQuality.Quality;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Site Supervisor quality rectification completion endpoints.
/// </summary>
public static class SupervisorQualityEndpoints
{
    public static IEndpointRouteBuilder MapSupervisorQualityEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/supervisor/projects/{projectId:guid}/tasks/{taskId:guid}/rectify",
                RectifyTask)
            .WithName("RectifyTask")
            .WithTags(ActiveProjectRoleTags.Supervisor)
            .WithSummary("Supervisor/PM marks rectification complete (upload ≠ publish).")
            .Produces<TaskQualityIssueReceiptDto>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        return app;
    }

    private static async Task<IResult> RectifyTask(
        Guid projectId,
        Guid taskId,
        TaskRectificationRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ActiveProjectQualitySharedHelpers.ResolveWorkspaceTaskAsync(
            httpContext, actorFactory, services, projectId, taskId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (ctx.Actor!.Role is not (ActorRole.SiteSupervisor or ActorRole.ContractorPm))
            return ActiveProjectHttpHelpers.Forbidden("Only assigned Supervisor/PM may mark rectification complete.");

        var result = TaskQualityIssueService.MarkRectified(
            ctx.Actor,
            ctx.State!,
            request?.EvidenceFileId,
            DateTimeOffset.UtcNow);

        return await ActiveProjectQualitySharedHelpers.PersistOrFailAsync(
            ctx.Workspace!, result, services, ctx.Snapshot!, cancellationToken);
    }
}
