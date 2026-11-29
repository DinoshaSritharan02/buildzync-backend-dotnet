using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.PlanningQuality.Quality;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Project Owner task-level defect flagging and inspection evidence linking endpoints.
/// </summary>
public static class OwnerTaskEndpoints
{
    public static IEndpointRouteBuilder MapOwnerTaskEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/milestones/{milestoneId:guid}/tasks/{taskId:guid}/flag-defect",
                FlagDefect)
            .WithName("FlagTaskDefect")
            .WithTags(ActiveProjectRoleTags.Owner)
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
            .WithTags(ActiveProjectRoleTags.Owner)
            .WithSummary("Owner links published evidence for inspection (no object-key disclosure).");

        return app;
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
            return ActiveProjectHttpHelpers.Forbidden("Only the project Owner may link owner-inspection evidence.");

        return await ActiveProjectTaskSharedEndpoints.LinkEvidenceAsync(
            projectId,
            taskId,
            request,
            gate.Actor,
            services,
            ownerInspection: true,
            cancellationToken);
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
            return ActiveProjectHttpHelpers.Forbidden("Only the project Owner may flag task quality issues.");

        if (request is null || string.IsNullOrWhiteSpace(request.IssueNote))
            return ActiveProjectHttpHelpers.BadRequest("issueNote is required.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var taskClient = services.GetService<ITaskPlanningReadClient>();
        var workspace = services.GetService<ITaskQualityIssueWorkspace>();
        if (taskClient is null || workspace is null)
            return ActiveProjectTaskSharedEndpoints.UnavailableQuality();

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
