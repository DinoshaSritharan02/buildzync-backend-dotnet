using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.PlanningQuality.Execution;
using BuildZync.Domain.Modules.PlanningQuality.Quality;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Project Owner milestone acceptance endpoints under Active Project.
/// </summary>
public static class OwnerEvidenceEndpoints
{
    public static IEndpointRouteBuilder MapOwnerEvidenceEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/milestones/{milestoneId:guid}/accept",
                AcceptMilestone)
            .WithName("AcceptMilestone")
            .WithTags(ActiveProjectRoleTags.Owner)
            .WithSummary("Owner accepts a milestone UnderReview (exact row version).");

        return app;
    }

    private static async Task<IResult> AcceptMilestone(
        Guid projectId,
        Guid milestoneId,
        MilestoneAcceptRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ProjectOwner)
            return ActiveProjectHttpHelpers.Forbidden("Only the Project Owner may accept milestones.");

        if (request is null)
            return ActiveProjectHttpHelpers.BadRequest("expectedRowVersion is required.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null || snapshot.Milestones.All(m => m.MilestoneId != milestoneId))
            return Results.NotFound();

        var workspace = services.GetService<IMilestoneExecutionWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var current = await workspace.GetAsync(projectId, milestoneId, cancellationToken);
        if (current is null)
            return Results.NotFound();

        // Open task-linked quality issues cannot be closed by milestone sign-off (M5-05 / M6-15).
        var quality = services.GetService<ITaskQualityIssueWorkspace>();
        var planning = services.GetService<ITaskPlanningReadClient>();
        if (quality is not null && planning is not null)
        {
            var tasks = await planning.ListTasksAsync(projectId, milestoneId, gate.Actor, cancellationToken);
            foreach (var task in tasks)
            {
                var state = quality.GetOrCreate(
                    task.TaskId, task.ProjectId, task.MilestoneId, task.PublishedToOwner);
                if (state.IsOpen)
                {
                    var denied = TaskQualityIssueService.RejectCloseViaMilestoneSignOff(state);
                    return QualityIssueHttp.ToFailureResult(denied.Error!);
                }
            }
        }

        var accepted = MilestoneLifecycleService.Transition(
            current,
            MilestoneStatus.CompletedAccepted,
            request.ExpectedRowVersion);

        if (!accepted.IsSuccess)
            return ActiveProjectEvidenceEndpoints.ExecFailure(accepted.Error!);

        workspace.Save(accepted.Value!.State);
        var next = accepted.Value.State;
        return Results.Ok(new MilestoneExecutionDto(
            next.MilestoneId,
            next.ProjectId,
            next.Status.ToString(),
            next.IsLocked,
            next.RowVersion));
    }
}
