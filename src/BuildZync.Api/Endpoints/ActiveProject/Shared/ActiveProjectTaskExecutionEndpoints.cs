using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.PlanningQuality.Execution;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Batch-12 task execution HTTP: assign / unassign / start / progress (M4-02).
/// </summary>
public static class ActiveProjectTaskExecutionEndpoints
{
    public static IEndpointRouteBuilder MapActiveProjectTaskExecutionEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/tasks/{taskId:guid}/assign",
                AssignTask)
            .WithName("AssignTask")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM assigns a task to a supervisor (exact row version).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/tasks/{taskId:guid}/unassign",
                UnassignTask)
            .WithName("UnassignTask")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM clears task assignee when not InProgress/ReadyForInspection.");

        app.MapPost(
                "/v1/supervisor/projects/{projectId:guid}/tasks/{taskId:guid}/start",
                StartTask)
            .WithName("StartTask")
            .WithTags("ActiveProject-Supervisor")
            .WithSummary("Supervisor starts a NotStarted assigned task → InProgress.");

        app.MapPost(
                "/v1/supervisor/projects/{projectId:guid}/tasks/{taskId:guid}/progress",
                UpdateProgress)
            .WithName("UpdateTaskProgress")
            .WithTags("ActiveProject-Supervisor")
            .WithSummary("Supervisor updates completion_pct (no identical double-count).");

        app.MapMethods(
                "/v1/supervisor/projects/{projectId:guid}/tasks/{taskId:guid}",
                ["PATCH"],
                UpdateProgress)
            .WithName("PatchSupervisorTaskProgress")
            .WithTags("ActiveProject-Supervisor")
            .WithSummary("Supervisor progress update (register synonym of /progress).");

        app.MapGet(
                "/v1/projects/{projectId:guid}/milestones/{milestoneId:guid}/execution",
                GetMilestoneExecution)
            .WithName("GetMilestoneExecution")
            .WithTags("ActiveProject-Shared")
            .WithSummary("Read-only milestone execution state.");

        app.MapGet(
                "/v1/projects/{projectId:guid}/tasks/{taskId:guid}/execution",
                GetTaskExecution)
            .WithName("GetTaskExecution")
            .WithTags("ActiveProject-Shared")
            .WithSummary("Read-only task execution progress vs lifecycle state.");

        return app;
    }

    private static async Task<IResult> GetTaskExecution(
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

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor!, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<ITaskExecutionWorkspace>();
        if (workspace is null)
            return Unavailable();

        var state = await workspace.GetAsync(projectId, taskId, cancellationToken);
        return state is null ? Results.NotFound() : Results.Ok(ToReceipt(state));
    }

    private static async Task<IResult> GetMilestoneExecution(
        Guid projectId,
        Guid milestoneId,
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
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IMilestoneExecutionWorkspace>();
        if (workspace is null)
            return Unavailable();

        var state = await workspace.GetAsync(projectId, milestoneId, cancellationToken);
        return state is null
            ? Results.NotFound()
            : Results.Ok(new MilestoneExecutionDto(
                state.MilestoneId,
                state.ProjectId,
                state.Status.ToString(),
                state.IsLocked,
                state.RowVersion));
    }

    private static async Task<IResult> AssignTask(
        Guid projectId,
        Guid taskId,
        TaskAssignRequest? request,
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
            return Forbidden("Only the Contractor PM may assign tasks.");

        if (request is null || request.AssigneeUserId == Guid.Empty)
            return BadRequest("assigneeUserId and expectedRowVersion are required.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<ITaskExecutionWorkspace>();
        if (workspace is null)
            return Unavailable();

        var task = await workspace.GetAsync(projectId, taskId, cancellationToken);
        if (task is null)
            return Results.NotFound();

        var assigned = TaskAssignmentService.Assign(
            task,
            request.AssigneeUserId,
            gate.Actor.UserId,
            request.ExpectedRowVersion,
            DateTimeOffset.UtcNow);

        if (!assigned.IsSuccess)
            return ExecFailure(assigned.Error!);

        workspace.Save(assigned.Value!.State);
        return Results.Ok(ToReceipt(assigned.Value.State));
    }

    private static async Task<IResult> UnassignTask(
        Guid projectId,
        Guid taskId,
        TaskUnassignRequest? request,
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
            return Forbidden("Only the Contractor PM may unassign tasks.");

        if (request is null)
            return BadRequest("expectedRowVersion is required.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<ITaskExecutionWorkspace>();
        if (workspace is null)
            return Unavailable();

        var task = await workspace.GetAsync(projectId, taskId, cancellationToken);
        if (task is null)
            return Results.NotFound();

        var cleared = TaskAssignmentService.Unassign(
            task,
            gate.Actor.UserId,
            request.ExpectedRowVersion,
            DateTimeOffset.UtcNow);

        if (!cleared.IsSuccess)
            return ExecFailure(cleared.Error!);

        workspace.Save(cleared.Value!.State);
        return Results.Ok(ToReceipt(cleared.Value.State));
    }

    private static async Task<IResult> StartTask(
        Guid projectId,
        Guid taskId,
        TaskStartRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.SiteSupervisor)
            return Forbidden("Only the assigned Site Supervisor may start tasks.");

        if (request is null)
            return BadRequest("expectedRowVersion is required.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<ITaskExecutionWorkspace>();
        if (workspace is null)
            return Unavailable();

        var task = await workspace.GetAsync(projectId, taskId, cancellationToken);
        if (task is null)
            return Results.NotFound();

        if (task.AssignedToUserId != gate.Actor.UserId)
            return Forbidden("Supervisor may only start tasks assigned to them.");

        var started = TaskLifecycleService.Transition(
            task,
            ProjectTaskStatus.InProgress,
            gate.Actor.UserId,
            request.ExpectedRowVersion,
            DateTimeOffset.UtcNow);

        if (!started.IsSuccess)
            return ExecFailure(started.Error!);

        workspace.Save(started.Value!.State);
        return Results.Ok(ToReceipt(started.Value.State));
    }

    private static async Task<IResult> UpdateProgress(
        Guid projectId,
        Guid taskId,
        TaskProgressRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role is not (ActorRole.SiteSupervisor or ActorRole.ContractorPm))
            return Forbidden("Only Supervisor or PM may update task progress.");

        if (request is null)
            return BadRequest("completionPct and expectedRowVersion are required.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<ITaskExecutionWorkspace>();
        if (workspace is null)
            return Unavailable();

        var task = await workspace.GetAsync(projectId, taskId, cancellationToken);
        if (task is null)
            return Results.NotFound();

        if (gate.Actor.Role == ActorRole.SiteSupervisor &&
            task.AssignedToUserId != gate.Actor.UserId)
        {
            return Forbidden("Supervisor may only update progress on their assigned tasks.");
        }

        var updated = TaskLifecycleService.UpdateProgress(
            task,
            request.CompletionPct,
            gate.Actor.UserId,
            request.ExpectedRowVersion,
            DateTimeOffset.UtcNow);

        if (!updated.IsSuccess)
            return ExecFailure(updated.Error!);

        workspace.Save(updated.Value!.State);
        return Results.Ok(ToReceipt(updated.Value.State));
    }

    private static TaskExecutionReceiptDto ToReceipt(TaskExecutionState state) =>
        new(
            state.TaskId,
            state.ProjectId,
            state.MilestoneId,
            state.Status.ToString(),
            state.CompletionPct,
            state.RowVersion,
            EvidenceId: null,
            EvidenceReviewState: null);

    private static IResult ExecFailure(ExecutionError error)
    {
        var status = error.Code switch
        {
            ExecutionErrorCode.StaleRevision => StatusCodes.Status409Conflict,
            ExecutionErrorCode.InvalidTransition => StatusCodes.Status409Conflict,
            ExecutionErrorCode.AlreadyAssigned => StatusCodes.Status409Conflict,
            ExecutionErrorCode.AssignmentRequired => StatusCodes.Status409Conflict,
            ExecutionErrorCode.DoubleCount => StatusCodes.Status409Conflict,
            ExecutionErrorCode.MilestoneLocked => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };

        return Results.Json(
            new
            {
                title = "Task execution rejected",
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
