using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.PlanningQuality.Execution;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Contractor PM task assignment and unassignment execution endpoints.
/// </summary>
public static class ContractorTaskExecutionEndpoints
{
    public static IEndpointRouteBuilder MapContractorTaskExecutionEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/tasks/{taskId:guid}/assign",
                AssignTask)
            .WithName("AssignTask")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM assigns a task to a supervisor (exact row version).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/tasks/{taskId:guid}/unassign",
                UnassignTask)
            .WithName("UnassignTask")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM clears task assignee when not InProgress/ReadyForInspection.");

        return app;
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
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may assign tasks.");

        if (request is null || request.AssigneeUserId == Guid.Empty)
            return ActiveProjectHttpHelpers.BadRequest("assigneeUserId and expectedRowVersion are required.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<ITaskExecutionWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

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
            return ActiveProjectTaskExecutionSharedEndpoints.ExecFailure(assigned.Error!);

        workspace.Save(assigned.Value!.State);
        return Results.Ok(ActiveProjectTaskExecutionSharedEndpoints.ToReceipt(assigned.Value.State));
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
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may unassign tasks.");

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

        var cleared = TaskAssignmentService.Unassign(
            task,
            gate.Actor.UserId,
            request.ExpectedRowVersion,
            DateTimeOffset.UtcNow);

        if (!cleared.IsSuccess)
            return ActiveProjectTaskExecutionSharedEndpoints.ExecFailure(cleared.Error!);

        workspace.Save(cleared.Value!.State);
        return Results.Ok(ActiveProjectTaskExecutionSharedEndpoints.ToReceipt(cleared.Value.State));
    }
}
