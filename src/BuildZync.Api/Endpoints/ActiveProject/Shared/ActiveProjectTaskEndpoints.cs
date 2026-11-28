using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.PlanningQuality;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.PlanningQuality.Quality;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Batch-2 Active Project task endpoints: milestone task list + Owner flag-defect.
/// </summary>
public static class ActiveProjectTaskEndpoints
{
    public static IEndpointRouteBuilder MapActiveProjectTaskEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet(
                "/v1/projects/{projectId:guid}/milestones/{milestoneId:guid}/tasks",
                ListMilestoneTasks)
            .WithName("GetMilestoneTasks")
            .WithTags("ActiveProject-Shared")
            .WithSummary("List milestone tasks with role-scoped projections (API v2.4 register path).")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status503ServiceUnavailable);

        app.MapGet(
                "/v1/projects/{projectId:guid}/milestones/{milestoneId:guid}/tasks/{taskId:guid}",
                GetMilestoneTask)
            .WithName("GetMilestoneTask")
            .WithTags("ActiveProject-Shared")
            .WithSummary("Get one milestone task with role-scoped projection (published flags for Owner).");

        app.MapGet(
                "/v1/projects/{projectId:guid}/tasks/{taskId:guid}/quality-issue",
                GetQualityIssue)
            .WithName("GetTaskQualityIssue")
            .WithTags("ActiveProject-Shared")
            .WithSummary("Get task-linked quality issue state after bind-to-existing-task semantics.");

        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/milestones/{milestoneId:guid}/tasks/{taskId:guid}/flag-defect",
                FlagDefect)
            .WithName("FlagTaskDefect")
            .WithTags("ActiveProject-Owner")
            .WithSummary("Owner flags a task-linked quality issue on published work (no standalone snag module).")
            .Produces<TaskQualityIssueReceiptDto>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status503ServiceUnavailable);

        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/tasks/{taskId:guid}/quality/evidence/owner-inspection",
                LinkOwnerInspectionEvidence)
            .WithName("LinkOwnerInspectionEvidence")
            .WithTags("ActiveProject-Owner")
            .WithSummary("Owner links published evidence for inspection (no object-key disclosure).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/tasks/{taskId:guid}/quality/evidence/rectification",
                LinkRectificationEvidence)
            .WithName("LinkRectificationEvidence")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM/Supervisor links rectification evidence (historical reference preserved).");

        return app;
    }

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

    private static async Task<IResult> LinkOwnerInspectionEvidence(
        Guid projectId,
        Guid taskId,
        QualityEvidenceLinkRequest? request,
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
            return Forbidden("Only the project Owner may link owner-inspection evidence.");

        return await LinkEvidence(
            projectId,
            taskId,
            request,
            gate.Actor,
            services,
            ownerInspection: true,
            cancellationToken);
    }

    private static async Task<IResult> LinkRectificationEvidence(
        Guid projectId,
        Guid taskId,
        QualityEvidenceLinkRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role is not (ActorRole.ContractorPm or ActorRole.SiteSupervisor))
            return Forbidden("Only Contractor PM or Supervisor may link rectification evidence.");

        return await LinkEvidence(
            projectId,
            taskId,
            request,
            gate.Actor,
            services,
            ownerInspection: false,
            cancellationToken);
    }

    private static async Task<IResult> LinkEvidence(
        Guid projectId,
        Guid taskId,
        QualityEvidenceLinkRequest? request,
        ActorContext actor,
        IServiceProvider services,
        bool ownerInspection,
        CancellationToken cancellationToken)
    {
        if (request is null || request.EvidenceId == Guid.Empty)
            return BadRequest("evidenceId is required.");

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
        {
            return Results.Json(
                new
                {
                    title = "Task planning read client unavailable",
                    status = StatusCodes.Status503ServiceUnavailable,
                    detail = "Enable BuildZync:EnableSyntheticFixtures in Development/Testing."
                },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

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

    private static async Task<IResult> FlagDefect(
        Guid projectId,
        Guid milestoneId,
        Guid taskId,
        TaskDefectFlagRequest? request,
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
        {
            return Results.Json(
                new
                {
                    title = "Forbidden",
                    status = StatusCodes.Status403Forbidden,
                    detail = "Only the project Owner may flag task quality issues."
                },
                statusCode: StatusCodes.Status403Forbidden);
        }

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
        if (snapshot is null)
            return Results.NotFound();

        var taskClient = services.GetService<ITaskPlanningReadClient>();
        var workspace = services.GetService<ITaskQualityIssueWorkspace>();
        if (taskClient is null || workspace is null)
        {
            return Results.Json(
                new
                {
                    title = "Quality issue workspace unavailable",
                    status = StatusCodes.Status503ServiceUnavailable,
                    detail = "Enable BuildZync:EnableSyntheticFixtures in Development/Testing."
                },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var planning = await taskClient.GetTaskAsync(
            projectId, milestoneId, taskId, gate.Actor, cancellationToken);
        var bound = TaskQualityIssueService.BindToExistingTask(
            taskId,
            projectId,
            milestoneId,
            planning?.ProjectId,
            planning?.PublishedToOwner ?? false);
        if (!bound.IsSuccess)
            return QualityIssueHttp.ToFailureResult(bound.Error!);

        var current = workspace.GetOrCreate(
            bound.Value!.TaskId,
            bound.Value.ProjectId,
            bound.Value.MilestoneId,
            bound.Value.PublishedToOwner);

        // Keep published flag aligned with planning source for first flag.
        if (current.IssueStatus == OwnerIssueStatus.None)
        {
            current = current with { PublishedToOwner = bound.Value.PublishedToOwner };
        }

        var flagged = TaskQualityIssueService.FlagIssue(
            gate.Actor,
            current,
            request.IssueNote,
            DateTimeOffset.UtcNow,
            eventId: null,
            inspectedEvidence: null);

        if (!flagged.IsSuccess)
        {
            var status = flagged.Error!.Code switch
            {
                QualityErrorCode.ActorNotInScope => StatusCodes.Status403Forbidden,
                QualityErrorCode.TaskNotPublished => StatusCodes.Status409Conflict,
                QualityErrorCode.InvalidIssueState => StatusCodes.Status409Conflict,
                QualityErrorCode.NoteRequired => StatusCodes.Status400BadRequest,
                _ => StatusCodes.Status400BadRequest
            };

            return Results.Json(
                new
                {
                    title = "Quality issue rejected",
                    status,
                    code = flagged.Error.Code,
                    detail = flagged.Error.Message
                },
                statusCode: status);
        }

        workspace.Save(flagged.Value!.State);
        var change = flagged.Value;

        var chat = services.GetService<IChatWorkspace>();
        if (chat is not null)
        {
            await QualityIssueHttp.EnqueueNotificationsAsync(
                change, snapshot, chat, cancellationToken);
        }

        // EvidenceFileId on request is accepted only as opaque id on the receipt when provided;
        // object keys / public URLs are never accepted on this path.
        var evidenceId = request.EvidenceFileId ?? change.AuditEvent.EvidenceFileId;

        return Results.Ok(new TaskQualityIssueReceiptDto(
            change.State.TaskId,
            change.State.ProjectId,
            change.State.MilestoneId,
            change.State.IssueStatus.ToString(),
            change.State.RoundNo,
            change.State.OwnerAccepted,
            change.State.PublishedToOwner,
            change.State.RectificationEvidenceRepublished,
            change.State.LatestIssueNote,
            change.AuditEvent.Id,
            change.AuditEvent.EventType.ToString(),
            evidenceId));
    }

    private static IResult Forbidden(string detail) =>
        Results.Json(
            new { title = "Forbidden", status = StatusCodes.Status403Forbidden, detail },
            statusCode: StatusCodes.Status403Forbidden);

    private static IResult BadRequest(string detail) =>
        Results.Json(
            new { title = "Bad Request", status = StatusCodes.Status400BadRequest, detail },
            statusCode: StatusCodes.Status400BadRequest);

    private static IResult UnavailablePlanning() =>
        Results.Json(
            new
            {
                title = "Task planning read client unavailable",
                status = StatusCodes.Status503ServiceUnavailable,
                detail = "Enable BuildZync:EnableSyntheticFixtures in Development/Testing."
            },
            statusCode: StatusCodes.Status503ServiceUnavailable);

    private static IResult UnavailableQuality() =>
        Results.Json(
            new
            {
                title = "Quality issue workspace unavailable",
                status = StatusCodes.Status503ServiceUnavailable,
                detail = "Enable BuildZync:EnableSyntheticFixtures in Development/Testing."
            },
            statusCode: StatusCodes.Status503ServiceUnavailable);
}
