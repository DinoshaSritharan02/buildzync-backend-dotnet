using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.ActiveProject;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.PlanningQuality.Quality;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Shared quality issue workspace resolution, persistence, and notification outbox helpers.
/// </summary>
internal static class ActiveProjectQualitySharedHelpers
{
    public static async Task<(
        ActorContext? Actor,
        TaskQualityIssueState? State,
        ITaskQualityIssueWorkspace? Workspace,
        ActiveProjectSnapshotDto? Snapshot,
        IResult? Error)> ResolveWorkspaceTaskAsync(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        Guid projectId,
        Guid taskId,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services, cancellationToken);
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

    public static async Task<IResult> PersistOrFailAsync(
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

    public static IResult Unavailable(string detail) =>
        Results.Json(
            new
            {
                title = "Service Unavailable",
                status = StatusCodes.Status503ServiceUnavailable,
                detail
            },
            statusCode: StatusCodes.Status503ServiceUnavailable);
}
