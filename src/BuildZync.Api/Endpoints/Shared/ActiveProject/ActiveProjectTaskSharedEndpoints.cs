using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.PlanningQuality;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.PlanningQuality.Quality;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Shared Active Project milestone task reads, quality issue snapshots, and shared evidence-linking helpers.
/// </summary>
public static class ActiveProjectTaskSharedEndpoints
{
    public static IEndpointRouteBuilder MapSharedTaskEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet(
                "/v1/projects/{projectId:guid}/milestones/{milestoneId:guid}/tasks",
                ListMilestoneTasks)
            .WithName("GetMilestoneTasks")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("List milestone tasks with role-scoped projections (API v2.4 register path).")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status503ServiceUnavailable);

        app.MapGet(
                "/v1/projects/{projectId:guid}/milestones/{milestoneId:guid}/tasks/{taskId:guid}",
                GetMilestoneTask)
            .WithName("GetMilestoneTask")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Get one milestone task with role-scoped projection (published flags for Owner).");

        app.MapGet(
                "/v1/projects/{projectId:guid}/tasks/{taskId:guid}/quality-issue",
                GetQualityIssue)
            .WithName("GetTaskQualityIssue")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Get task-linked quality issue state after bind-to-existing-task semantics.");

        return app;
    }

    internal static async Task<IResult> LinkEvidenceAsync(
        Guid projectId,
        Guid taskId,
        QualityEvidenceLinkRequest? request,
        ActorContext actor,
        IServiceProvider services,
        bool ownerInspection,
        CancellationToken cancellationToken)
    {
        if (request is null || request.EvidenceId == Guid.Empty)
            return ActiveProjectHttpHelpers.BadRequest("evidenceId is required.");

        var snapshotClient = services.GetService<IActiveProjectReadClient>();
        if (snapshotClient is null)
            return UnavailableQuality();

        var snapshot = await snapshotClient.GetSnapshotAsync(projectId, actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var taskClient = services.GetService<ITaskPlanningReadClient>();
        var quality = services.GetService<ITaskQualityIssueWorkspace>();
        var media = services.GetService<IEvidenceMediaWorkspace>();
        if (taskClient is null || quality is null || media is null)
            return UnavailableQuality();

        var planning = await taskClient.GetTaskByIdAsync(projectId, taskId, actor, cancellationToken);
        var bound = TaskQualityIssueService.BindToExistingTask(
            taskId,
            projectId,
            planning?.MilestoneId ?? Guid.Empty,
            planning?.ProjectId,
            planning?.PublishedToOwner ?? false);
        if (!bound.IsSuccess)
            return QualityIssueHttp.ToFailureResult(bound.Error!);

        var issue = quality.Get(taskId) ?? bound.Value!;
        var evidence = await media.GetEvidenceAsync(request.EvidenceId, cancellationToken);
        if (evidence is null)
            return Results.NotFound();

        var linked = ownerInspection
            ? TaskQualityIssueEvidenceLinker.LinkForOwnerInspection(issue, evidence, DateTimeOffset.UtcNow)
            : TaskQualityIssueEvidenceLinker.LinkForRectification(issue, evidence, DateTimeOffset.UtcNow);

        if (!linked.IsSuccess)
            return QualityIssueHttp.ToFailureResult(linked.Error!);

        var reference = linked.Value!;
        return Results.Ok(new QualityIssueEvidenceReferenceDto(
            reference.EvidenceId,
            reference.FileAssetId,
            reference.TaskId,
            reference.ProjectId,
            reference.EvidenceVersion,
            reference.ReviewStateAtLink,
            reference.LinkedAt,
            reference.LinkPurpose));
    }

    internal static IResult UnavailableQuality() =>
        Results.Json(
            new
            {
                title = "Quality issue workspace unavailable",
                status = StatusCodes.Status503ServiceUnavailable,
                detail = "Enable BuildZync:EnableSyntheticFixtures in Development/Testing."
            },
            statusCode: StatusCodes.Status503ServiceUnavailable);

    private static async Task<IResult> GetMilestoneTask(
        Guid projectId,
        Guid milestoneId,
        Guid taskId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        RoleScopedPlanningProjectionPolicy planningPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor!, cancellationToken);
        if (snapshot is null || snapshot.Milestones.All(m => m.MilestoneId != milestoneId))
            return Results.NotFound();

        var taskClient = services.GetService<ITaskPlanningReadClient>();
        if (taskClient is null)
            return UnavailablePlanning();

        var source = await taskClient.GetTaskAsync(
            projectId, milestoneId, taskId, gate.Actor!, cancellationToken);
        if (source is null)
            return Results.NotFound();

        try
        {
            object? payload = gate.Actor!.Role switch
            {
                ActorRole.ContractorPm => planningPolicy.ProjectForPm(gate.Actor, source),
                ActorRole.SiteSupervisor => planningPolicy.ProjectForSupervisor(gate.Actor, source),
                ActorRole.ProjectOwner => planningPolicy.ProjectForOwner(gate.Actor, source),
                _ => null
            };

            return payload is null ? Results.NotFound() : Results.Ok(payload);
        }
        catch (UnauthorizedAccessException ex)
        {
            return Results.Json(
                new { title = "Forbidden", status = 403, detail = ex.Message },
                statusCode: StatusCodes.Status403Forbidden);
        }
    }

    private static async Task<IResult> GetQualityIssue(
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

        var taskClient = services.GetService<ITaskPlanningReadClient>();
        var workspace = services.GetService<ITaskQualityIssueWorkspace>();
        if (taskClient is null || workspace is null)
            return UnavailableQuality();

        var planning = await taskClient.GetTaskByIdAsync(projectId, taskId, gate.Actor!, cancellationToken);
        var bound = TaskQualityIssueService.BindToExistingTask(
            taskId,
            projectId,
            planning?.MilestoneId ?? Guid.Empty,
            planning?.ProjectId,
            planning?.PublishedToOwner ?? false);
        if (!bound.IsSuccess)
            return QualityIssueHttp.ToFailureResult(bound.Error!);

        var current = workspace.Get(taskId) ?? bound.Value!;
        if (gate.Actor!.Role == ActorRole.ProjectOwner && !current.PublishedToOwner)
            return Results.NotFound();

        return Results.Ok(new TaskQualityIssueReceiptDto(
            current.TaskId,
            current.ProjectId,
            current.MilestoneId,
            current.IssueStatus.ToString(),
            current.RoundNo,
            current.OwnerAccepted,
            current.PublishedToOwner,
            current.RectificationEvidenceRepublished,
            current.LatestIssueNote,
            DefectEventId: Guid.Empty,
            DefectEventType: "Snapshot",
            EvidenceFileId: null));
    }

    private static async Task<IResult> ListMilestoneTasks(
        Guid projectId,
        Guid milestoneId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        RoleScopedPlanningProjectionPolicy planningPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor!, cancellationToken);
        if (snapshot is null || snapshot.Milestones.All(m => m.MilestoneId != milestoneId))
            return Results.NotFound();

        var taskClient = services.GetService<ITaskPlanningReadClient>();
        if (taskClient is null)
            return UnavailablePlanning();

        var sources = await taskClient.ListTasksAsync(
            projectId, milestoneId, gate.Actor!, cancellationToken);

        try
        {
            object payload = gate.Actor!.Role switch
            {
                ActorRole.ContractorPm => sources
                    .Select(s => planningPolicy.ProjectForPm(gate.Actor, s))
                    .ToList(),
                ActorRole.SiteSupervisor => sources
                    .Select(s => planningPolicy.ProjectForSupervisor(gate.Actor, s))
                    .ToList(),
                ActorRole.ProjectOwner => sources
                    .Select(s => planningPolicy.ProjectForOwner(gate.Actor, s))
                    .Where(dto => dto is not null)
                    .Select(dto => dto!)
                    .ToList(),
                _ => Array.Empty<object>()
            };

            return Results.Ok(payload);
        }
        catch (UnauthorizedAccessException ex)
        {
            return Results.Json(
                new { title = "Forbidden", status = 403, detail = ex.Message },
                statusCode: StatusCodes.Status403Forbidden);
        }
    }

    private static IResult UnavailablePlanning() =>
        Results.Json(
            new
            {
                title = "Task planning read client unavailable",
                status = StatusCodes.Status503ServiceUnavailable,
                detail = "Enable BuildZync:EnableSyntheticFixtures in Development/Testing."
            },
            statusCode: StatusCodes.Status503ServiceUnavailable);
}
