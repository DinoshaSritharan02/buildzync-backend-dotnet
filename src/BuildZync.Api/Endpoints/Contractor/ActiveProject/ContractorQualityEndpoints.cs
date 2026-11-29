using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.PlanningQuality.Quality;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Contractor PM quality lifecycle endpoints: assign rectification and publish/republish tasks.
/// </summary>
public static class ContractorQualityEndpoints
{
    public static IEndpointRouteBuilder MapContractorQualityEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/tasks/{taskId:guid}/assign-rectification",
                AssignRectification)
            .WithName("AssignTaskRectification")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM assigns a distinct rectification task for an open Flagged quality issue.")
            .Produces<TaskQualityIssueReceiptDto>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/tasks/{taskId:guid}/publish",
                PublishTask)
            .WithName("PublishTask")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM publishes task to Owner; when rectifying, republishes for re-inspection.")
            .Produces<TaskQualityIssueReceiptDto>(StatusCodes.Status200OK)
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
        var ctx = await ActiveProjectQualitySharedHelpers.ResolveWorkspaceTaskAsync(
            httpContext, actorFactory, services, projectId, taskId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (ctx.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may assign rectification.");

        if (request is null || request.RectificationTaskId == Guid.Empty)
            return ActiveProjectHttpHelpers.BadRequest("rectificationTaskId is required.");

        var result = TaskQualityIssueService.AssignRectification(
            ctx.Actor,
            ctx.State!,
            request.RectificationTaskId,
            DateTimeOffset.UtcNow);

        return await ActiveProjectQualitySharedHelpers.PersistOrFailAsync(
            ctx.Workspace!, result, services, ctx.Snapshot!, cancellationToken);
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
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may publish tasks.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var taskClient = services.GetService<ITaskPlanningReadClient>();
        var workspace = services.GetService<ITaskQualityIssueWorkspace>();
        if (taskClient is null || workspace is null)
            return ActiveProjectQualitySharedHelpers.Unavailable("Task quality workspace unavailable.");

        var planning = await taskClient.GetTaskByIdAsync(projectId, taskId, gate.Actor, cancellationToken);
        if (planning is null)
            return Results.NotFound();

        var publishedPlanning = await taskClient.MarkPublishedToOwnerAsync(
            projectId, taskId, gate.Actor, cancellationToken);
        if (publishedPlanning is null)
            return ActiveProjectHttpHelpers.Forbidden("PM could not publish this task.");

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

            return await ActiveProjectQualitySharedHelpers.PersistOrFailAsync(
                workspace, republished, services, snapshot, cancellationToken);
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
}
