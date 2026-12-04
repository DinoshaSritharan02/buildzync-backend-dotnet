using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations.Media;
using BuildZync.Domain.Modules.PlanningQuality.Execution;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Site Supervisor task completion and evidence submission endpoints.
/// </summary>
public static class SupervisorEvidenceEndpoints
{
    public static IEndpointRouteBuilder MapSupervisorEvidenceEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/supervisor/projects/{projectId:guid}/tasks/{taskId:guid}/complete",
                CompleteTask)
            .WithName("CompleteSupervisorTask")
            .WithTags(ActiveProjectRoleTags.Supervisor)
            .WithSummary("Supervisor submits task evidence and moves task to ReadyForInspection.");

        return app;
    }

    private static async Task<IResult> CompleteTask(
        Guid projectId,
        Guid taskId,
        TaskCompleteRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.SiteSupervisor)
            return ActiveProjectHttpHelpers.Forbidden("Only the assigned Site Supervisor may complete/submit tasks.");

        if (request is null)
            return ActiveProjectHttpHelpers.BadRequest("Request body is required.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var evidenceWs = services.GetService<IEvidenceMediaWorkspace>();
        var taskWs = services.GetService<ITaskExecutionWorkspace>();
        if (evidenceWs is null || taskWs is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var task = await taskWs.GetAsync(projectId, taskId, cancellationToken);
        if (task is null)
            return Results.NotFound();

        var intent = await evidenceWs.GetIntentAsync(request.UploadIntentId, cancellationToken);
        var asset = await evidenceWs.GetAssetAsync(request.FileAssetId, cancellationToken);
        if (intent is null || asset is null)
            return Results.NotFound();

        var existingForIntent = await evidenceWs.ListEvidenceForIntentAsync(
            request.UploadIntentId, cancellationToken);

        var evidence = EvidenceMediaService.SubmitTaskEvidence(
            gate.Actor,
            intent,
            asset,
            taskId,
            request.EvidenceVersion ?? 1,
            DateTimeOffset.UtcNow,
            existingForIntent);

        if (!evidence.IsSuccess)
            return ActiveProjectEvidenceEndpoints.MediaFailure(evidence.Error!);

        var transition = TaskLifecycleService.Transition(
            task,
            ProjectTaskStatus.ReadyForInspection,
            gate.Actor.UserId,
            request.ExpectedRowVersion,
            DateTimeOffset.UtcNow,
            reason: null,
            completionPct: 100);

        if (!transition.IsSuccess)
            return ActiveProjectEvidenceEndpoints.ExecFailure(transition.Error!);

        evidenceWs.SaveEvidence(evidence.Value!);
        taskWs.Save(transition.Value!.State);

        return Results.Ok(new TaskExecutionReceiptDto(
            transition.Value.State.TaskId,
            transition.Value.State.ProjectId,
            transition.Value.State.MilestoneId,
            transition.Value.State.Status.ToString(),
            transition.Value.State.CompletionPct,
            transition.Value.State.RowVersion,
            evidence.Value!.Id,
            evidence.Value.ReviewState.ToString()));
    }
}
