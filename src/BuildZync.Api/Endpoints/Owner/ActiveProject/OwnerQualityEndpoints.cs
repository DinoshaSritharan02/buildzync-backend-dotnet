using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.PlanningQuality.Quality;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Project Owner task acceptance and quality issue reopening endpoints.
/// </summary>
public static class OwnerQualityEndpoints
{
    public static IEndpointRouteBuilder MapOwnerQualityEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/milestones/{milestoneId:guid}/tasks/{taskId:guid}/accept",
                AcceptTask)
            .WithName("AcceptTask")
            .WithTags(ActiveProjectRoleTags.Owner)
            .WithSummary("Owner accepts published task, or accepts quality resolution after republish.")
            .Produces<TaskQualityIssueReceiptDto>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/milestones/{milestoneId:guid}/tasks/{taskId:guid}/reopen",
                ReopenTaskIssue)
            .WithName("ReopenTaskIssue")
            .WithTags(ActiveProjectRoleTags.Owner)
            .WithSummary("Owner reopens a re-published rectification during re-inspection.")
            .Produces<TaskQualityIssueReceiptDto>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        return app;
    }

    private static async Task<IResult> AcceptTask(
        Guid projectId,
        Guid milestoneId,
        Guid taskId,
        TaskAcceptRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ProjectOwner)
            return ActiveProjectHttpHelpers.Forbidden("Only the project Owner may accept tasks.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null || snapshot.Milestones.All(m => m.MilestoneId != milestoneId))
            return Results.NotFound();

        var taskClient = services.GetService<ITaskPlanningReadClient>();
        var workspace = services.GetService<ITaskQualityIssueWorkspace>();
        if (taskClient is null || workspace is null)
            return ActiveProjectQualitySharedHelpers.Unavailable("Task quality workspace unavailable.");

        var planning = await taskClient.GetTaskAsync(
            projectId, milestoneId, taskId, gate.Actor, cancellationToken);
        if (planning is null)
            return Results.NotFound();

        var state = workspace.GetOrCreate(
            planning.TaskId,
            planning.ProjectId,
            planning.MilestoneId,
            planning.PublishedToOwner);

        if (state.IssueStatus == OwnerIssueStatus.Rectifying && state.RectificationEvidenceRepublished)
        {
            var resolved = TaskQualityIssueService.OwnerAcceptResolution(
                gate.Actor,
                state,
                DateTimeOffset.UtcNow,
                expectedRoundNo: request?.ExpectedRoundNo ?? state.RoundNo);

            return await ActiveProjectQualitySharedHelpers.PersistOrFailAsync(
                workspace, resolved, services, snapshot, cancellationToken);
        }

        if (!state.PublishedToOwner && !planning.PublishedToOwner)
        {
            return Results.Json(
                new
                {
                    title = "Conflict",
                    status = StatusCodes.Status409Conflict,
                    code = QualityErrorCode.TaskNotPublished,
                    detail = "Owner can accept only published tasks."
                },
                statusCode: StatusCodes.Status409Conflict);
        }

        if (state.IsOpen)
        {
            return Results.Json(
                new
                {
                    title = "Conflict",
                    status = StatusCodes.Status409Conflict,
                    code = QualityErrorCode.InvalidIssueState,
                    detail = "Open quality issue must be resolved via republish + Owner accept path."
                },
                statusCode: StatusCodes.Status409Conflict);
        }

        var accepted = state with
        {
            PublishedToOwner = true,
            OwnerAccepted = true,
            IssueStatus = state.IssueStatus == OwnerIssueStatus.None
                ? OwnerIssueStatus.Resolved
                : state.IssueStatus
        };
        workspace.Save(accepted);

        return Results.Ok(new TaskQualityIssueReceiptDto(
            accepted.TaskId,
            accepted.ProjectId,
            accepted.MilestoneId,
            accepted.IssueStatus.ToString(),
            accepted.RoundNo,
            accepted.OwnerAccepted,
            accepted.PublishedToOwner,
            accepted.RectificationEvidenceRepublished,
            accepted.LatestIssueNote,
            Guid.NewGuid(),
            "Accepted",
            EvidenceFileId: null));
    }

    private static async Task<IResult> ReopenTaskIssue(
        Guid projectId,
        Guid milestoneId,
        Guid taskId,
        TaskIssueReopenRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ProjectOwner)
            return ActiveProjectHttpHelpers.Forbidden("Only the project Owner may reopen task issues.");

        if (request is null || string.IsNullOrWhiteSpace(request.IssueNote))
            return ActiveProjectHttpHelpers.BadRequest("issueNote is required.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null || snapshot.Milestones.All(m => m.MilestoneId != milestoneId))
            return Results.NotFound();

        var taskClient = services.GetService<ITaskPlanningReadClient>();
        var workspace = services.GetService<ITaskQualityIssueWorkspace>();
        if (taskClient is null || workspace is null)
            return ActiveProjectQualitySharedHelpers.Unavailable("Task quality workspace unavailable.");

        var planning = await taskClient.GetTaskAsync(
            projectId, milestoneId, taskId, gate.Actor, cancellationToken);
        if (planning is null)
            return Results.NotFound();

        var state = workspace.GetOrCreate(
            planning.TaskId,
            planning.ProjectId,
            planning.MilestoneId,
            planning.PublishedToOwner);

        var reopened = TaskQualityIssueService.OwnerReopen(
            gate.Actor,
            state,
            request.IssueNote,
            DateTimeOffset.UtcNow,
            expectedRoundNo: request.ExpectedRoundNo ?? state.RoundNo);

        return await ActiveProjectQualitySharedHelpers.PersistOrFailAsync(
            workspace, reopened, services, snapshot, cancellationToken);
    }
}
