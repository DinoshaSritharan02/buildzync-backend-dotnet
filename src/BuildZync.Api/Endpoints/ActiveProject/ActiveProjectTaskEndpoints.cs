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
            .WithTags("ActiveProject")
            .WithSummary("List milestone tasks with role-scoped projections (API v2.4 register path).")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status503ServiceUnavailable);

        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/milestones/{milestoneId:guid}/tasks/{taskId:guid}/flag-defect",
                FlagDefect)
            .WithName("FlagTaskDefect")
            .WithTags("ActiveProject")
            .WithSummary("Owner flags a task-linked quality issue on published work (no standalone snag module).")
            .Produces<TaskQualityIssueReceiptDto>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status503ServiceUnavailable);

        return app;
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
        var gate = SyntheticActorEndpointGate.ResolveActorAndProjectClient(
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
        var gate = SyntheticActorEndpointGate.ResolveActorAndProjectClient(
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
        if (planning is null)
            return Results.NotFound();

        var current = workspace.GetOrCreate(
            planning.TaskId,
            planning.ProjectId,
            planning.MilestoneId,
            planning.PublishedToOwner);

        // Keep published flag aligned with planning source for first flag.
        if (current.IssueStatus == OwnerIssueStatus.None)
        {
            current = current with { PublishedToOwner = planning.PublishedToOwner };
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
}
