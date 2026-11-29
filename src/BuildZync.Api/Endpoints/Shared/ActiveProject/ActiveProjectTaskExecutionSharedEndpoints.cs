using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Domain.Modules.PlanningQuality.Execution;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Shared Active Project task and milestone execution read endpoints and shared execution receipt/error helpers.
/// </summary>
public static class ActiveProjectTaskExecutionSharedEndpoints
{
    public static IEndpointRouteBuilder MapSharedTaskExecutionEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet(
                "/v1/projects/{projectId:guid}/milestones/{milestoneId:guid}/execution",
                GetMilestoneExecution)
            .WithName("GetMilestoneExecution")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Read-only milestone execution state.");

        app.MapGet(
                "/v1/projects/{projectId:guid}/tasks/{taskId:guid}/execution",
                GetTaskExecution)
            .WithName("GetTaskExecution")
            .WithTags(ActiveProjectRoleTags.Shared)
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
            return ActiveProjectHttpHelpers.Unavailable();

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
            return ActiveProjectHttpHelpers.Unavailable();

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

    internal static TaskExecutionReceiptDto ToReceipt(TaskExecutionState state) =>
        new(
            state.TaskId,
            state.ProjectId,
            state.MilestoneId,
            state.Status.ToString(),
            state.CompletionPct,
            state.RowVersion,
            EvidenceId: null,
            EvidenceReviewState: null);

    internal static IResult ExecFailure(ExecutionError error)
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

        return ActiveProjectHttpHelpers.DomainError(
            "Task execution rejected",
            status,
            error.Code.ToString(),
            error.Message);
    }
}
