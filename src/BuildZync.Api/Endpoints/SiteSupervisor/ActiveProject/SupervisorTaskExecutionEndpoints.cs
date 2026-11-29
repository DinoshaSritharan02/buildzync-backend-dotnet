using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.PlanningQuality.Execution;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Site Supervisor task start and progress tracking endpoints.
/// </summary>
public static class SupervisorTaskExecutionEndpoints
{
    public static IEndpointRouteBuilder MapSupervisorTaskExecutionEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/supervisor/projects/{projectId:guid}/tasks/{taskId:guid}/start",
                StartTask)
            .WithName("StartTask")
            .WithTags(ActiveProjectRoleTags.Supervisor)
            .WithSummary("Supervisor starts a NotStarted assigned task → InProgress.");

        app.MapPost(
                "/v1/supervisor/projects/{projectId:guid}/tasks/{taskId:guid}/progress",
                UpdateProgress)
            .WithName("UpdateTaskProgress")
            .WithTags(ActiveProjectRoleTags.Supervisor)
            .WithSummary("Supervisor updates completion_pct (no identical double-count).");

        app.MapMethods(
                "/v1/supervisor/projects/{projectId:guid}/tasks/{taskId:guid}",
                ["PATCH"],
                UpdateProgress)
            .WithName("PatchSupervisorTaskProgress")
            .WithTags(ActiveProjectRoleTags.Supervisor)
            .WithSummary("Supervisor progress update (register synonym of /progress).");

        return app;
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
            return ActiveProjectHttpHelpers.Forbidden("Only the assigned Site Supervisor may start tasks.");

        if (request is null)
            return ActiveProjectHttpHelpers.BadRequest("expectedRowVersion is required.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<ITaskExecutionWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var task = await workspace.GetAsync(projectId, taskId, cancellationToken);
        if (task is null)
            return Results.NotFound();

        if (task.AssignedToUserId != gate.Actor.UserId)
            return ActiveProjectHttpHelpers.Forbidden("Supervisor may only start tasks assigned to them.");

        var started = TaskLifecycleService.Transition(
            task,
            ProjectTaskStatus.InProgress,
            gate.Actor.UserId,
            request.ExpectedRowVersion,
            DateTimeOffset.UtcNow);

        if (!started.IsSuccess)
            return ActiveProjectTaskExecutionSharedEndpoints.ExecFailure(started.Error!);

        workspace.Save(started.Value!.State);
        return Results.Ok(ActiveProjectTaskExecutionSharedEndpoints.ToReceipt(started.Value.State));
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
            return ActiveProjectHttpHelpers.Forbidden("Only Supervisor or PM may update task progress.");

        if (request is null)
            return ActiveProjectHttpHelpers.BadRequest("completionPct and expectedRowVersion are required.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<ITaskExecutionWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var task = await workspace.GetAsync(projectId, taskId, cancellationToken);
        if (task is null)
            return Results.NotFound();

        if (gate.Actor.Role == ActorRole.SiteSupervisor &&
            task.AssignedToUserId != gate.Actor.UserId)
        {
            return ActiveProjectHttpHelpers.Forbidden("Supervisor may only update progress on their assigned tasks.");
        }

        var updated = TaskLifecycleService.UpdateProgress(
            task,
            request.CompletionPct,
            gate.Actor.UserId,
            request.ExpectedRowVersion,
            DateTimeOffset.UtcNow);

        if (!updated.IsSuccess)
            return ActiveProjectTaskExecutionSharedEndpoints.ExecFailure(updated.Error!);

        workspace.Save(updated.Value!.State);
        return Results.Ok(ActiveProjectTaskExecutionSharedEndpoints.ToReceipt(updated.Value.State));
    }
}
