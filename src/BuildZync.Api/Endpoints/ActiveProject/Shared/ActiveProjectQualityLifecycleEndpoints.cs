using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.ActiveProject;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.PlanningQuality.Quality;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Batch-3 quality lifecycle HTTP: assign → rectify → publish/republish → Owner accept.
/// Reuses M5-05 domain transitions; no standalone snag module.
/// </summary>
public static class ActiveProjectQualityLifecycleEndpoints
{
    public static IEndpointRouteBuilder MapActiveProjectQualityLifecycleEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/tasks/{taskId:guid}/assign-rectification",
                AssignRectification)
            .WithName("AssignTaskRectification")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM assigns a distinct rectification task for an open Flagged quality issue.")
            .Produces<TaskQualityIssueReceiptDto>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        app.MapPost(
                "/v1/supervisor/projects/{projectId:guid}/tasks/{taskId:guid}/rectify",
                RectifyTask)
            .WithName("RectifyTask")
            .WithTags("ActiveProject-Supervisor")
            .WithSummary("Supervisor/PM marks rectification complete (upload ≠ publish).")
            .Produces<TaskQualityIssueReceiptDto>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/tasks/{taskId:guid}/publish",
                PublishTask)
            .WithName("PublishTask")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM publishes task to Owner; when rectifying, republishes for re-inspection.")
            .Produces<TaskQualityIssueReceiptDto>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/milestones/{milestoneId:guid}/tasks/{taskId:guid}/accept",
                AcceptTask)
            .WithName("AcceptTask")
            .WithTags("ActiveProject-Owner")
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
            .WithTags("ActiveProject-Owner")
            .WithSummary("Owner reopens a re-published rectification during re-inspection.")
            .Produces<TaskQualityIssueReceiptDto>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        return app;
    }

    private static async Task<IResult> AssignRectification(
        Guid projectId,
        Guid taskId,
        AssignRectificationRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ResolveWorkspaceTask(httpContext, actorFactory, services, projectId, taskId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (ctx.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may assign rectification.");

        if (request is null || request.RectificationTaskId == Guid.Empty)
        {
            return Results.Json(
                new { title = "Bad Request", status = 400, detail = "rectificationTaskId is required." },
                statusCode: StatusCodes.Status400BadRequest);
        }

        var result = TaskQualityIssueService.AssignRectification(
            ctx.Actor,
            ctx.State!,
            request.RectificationTaskId,
            DateTimeOffset.UtcNow);

        return await PersistOrFail(ctx.Workspace!, result, services, ctx.Snapshot!, cancellationToken);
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
        var ctx = await ResolveWorkspaceTask(httpContext, actorFactory, services, projectId, taskId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (ctx.Actor!.Role is not (ActorRole.SiteSupervisor or ActorRole.ContractorPm))
            return Forbidden("Only assigned Supervisor/PM may mark rectification complete.");

        var result = TaskQualityIssueService.MarkRectified(
            ctx.Actor,
            ctx.State!,
            request?.EvidenceFileId,
            DateTimeOffset.UtcNow);

        return await PersistOrFail(ctx.Workspace!, result, services, ctx.Snapshot!, cancellationToken);
    }

    private static async Task<IResult> PublishTask(
        Guid projectId,
        Guid taskId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may publish tasks.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var taskClient = services.GetService<ITaskPlanningReadClient>();
        var workspace = services.GetService<ITaskQualityIssueWorkspace>();
        if (taskClient is null || workspace is null)
            return Unavailable("Task quality workspace unavailable.");

        var planning = await taskClient.GetTaskByIdAsync(projectId, taskId, gate.Actor, cancellationToken);
        if (planning is null)
            return Results.NotFound();

        var publishedPlanning = await taskClient.MarkPublishedToOwnerAsync(
            projectId, taskId, gate.Actor, cancellationToken);
        if (publishedPlanning is null)
            return Forbidden("PM could not publish this task.");

        var state = workspace.GetOrCreate(
            publishedPlanning.TaskId,
            publishedPlanning.ProjectId,
            publishedPlanning.MilestoneId,
            publishedToOwner: true);

        // Open rectification → explicit republish for Owner re-inspection (publish ≠ auto-accept).
        if (state.IssueStatus == OwnerIssueStatus.Rectifying)
        {
            var republished = TaskQualityIssueService.RepublishForReinspection(
                gate.Actor,
                state,
                DateTimeOffset.UtcNow,
                expectedRoundNo: state.RoundNo);

            return await PersistOrFail(workspace, republished, services, snapshot, cancellationToken);
        }

        // No open rectification cycle — record published healthy/accepted-pending state.
        var next = state with { PublishedToOwner = true };
        workspace.Save(next);
        return Results.Ok(new TaskQualityIssueReceiptDto(
            next.TaskId,
            next.ProjectId,
            next.MilestoneId,
            next.IssueStatus.ToString(),
            next.RoundNo,
            next.OwnerAccepted,
            next.PublishedToOwner,
            next.RectificationEvidenceRepublished,
            next.LatestIssueNote,
            Guid.NewGuid(),
            "Published",
            EvidenceFileId: null));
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
            return Forbidden("Only the project Owner may accept tasks.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null || snapshot.Milestones.All(m => m.MilestoneId != milestoneId))
            return Results.NotFound();

        var taskClient = services.GetService<ITaskPlanningReadClient>();
        var workspace = services.GetService<ITaskQualityIssueWorkspace>();
        if (taskClient is null || workspace is null)
            return Unavailable("Task quality workspace unavailable.");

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

            return await PersistOrFail(workspace, resolved, services, snapshot, cancellationToken);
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
            return Forbidden("Only the project Owner may reopen task issues.");

        if (request is null || string.IsNullOrWhiteSpace(request.IssueNote))
        {
            return Results.Json(
                new
                {
                    title = "Bad Request",
                    status = StatusCodes.Status400BadRequest,
                    detail = "issueNote is required."
                },
                statusCode: StatusCodes.Status400BadRequest);
        }

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null || snapshot.Milestones.All(m => m.MilestoneId != milestoneId))
            return Results.NotFound();

        var taskClient = services.GetService<ITaskPlanningReadClient>();
        var workspace = services.GetService<ITaskQualityIssueWorkspace>();
        if (taskClient is null || workspace is null)
            return Unavailable("Task quality workspace unavailable.");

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

        return await PersistOrFail(workspace, reopened, services, snapshot, cancellationToken);
    }

    private static async Task<(
        ActorContext? Actor,
        TaskQualityIssueState? State,
        ITaskQualityIssueWorkspace? Workspace,
        ActiveProjectSnapshotDto? Snapshot,
        IResult? Error)> ResolveWorkspaceTask(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        Guid projectId,
        Guid taskId,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return (null, null, null, null, gate.Error);

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor!, cancellationToken);
        if (snapshot is null)
            return (null, null, null, null, Results.NotFound());

        var taskClient = services.GetService<ITaskPlanningReadClient>();
        var workspace = services.GetService<ITaskQualityIssueWorkspace>();
        if (taskClient is null || workspace is null)
            return (null, null, null, null, Unavailable("Task quality workspace unavailable."));

        var planning = await taskClient.GetTaskByIdAsync(projectId, taskId, gate.Actor!, cancellationToken);
        if (planning is null)
            return (null, null, null, null, Results.NotFound());

        var state = workspace.GetOrCreate(
            planning.TaskId,
            planning.ProjectId,
            planning.MilestoneId,
            planning.PublishedToOwner);

        if (state.IssueStatus == OwnerIssueStatus.None)
            state = state with { PublishedToOwner = planning.PublishedToOwner };

        return (gate.Actor, state, workspace, snapshot, null);
    }

    private static async Task<IResult> PersistOrFail(
        ITaskQualityIssueWorkspace workspace,
        QualityResult<TaskQualityIssueChange> result,
        IServiceProvider services,
        ActiveProjectSnapshotDto snapshot,
        CancellationToken cancellationToken)
    {
        if (!result.IsSuccess)
            return QualityIssueHttp.ToFailureResult(result.Error!);

        workspace.Save(result.Value!.State);

        var chat = services.GetService<IChatWorkspace>();
        if (chat is not null)
        {
            await QualityIssueHttp.EnqueueNotificationsAsync(
                result.Value, snapshot, chat, cancellationToken);
        }

        return Results.Ok(QualityIssueHttp.ToReceipt(result.Value));
    }

    private static IResult Forbidden(string detail) =>
        Results.Json(
            new { title = "Forbidden", status = StatusCodes.Status403Forbidden, detail },
            statusCode: StatusCodes.Status403Forbidden);

    private static IResult Unavailable(string detail) =>
        Results.Json(
            new
            {
                title = "Service Unavailable",
                status = StatusCodes.Status503ServiceUnavailable,
                detail
            },
            statusCode: StatusCodes.Status503ServiceUnavailable);
}
