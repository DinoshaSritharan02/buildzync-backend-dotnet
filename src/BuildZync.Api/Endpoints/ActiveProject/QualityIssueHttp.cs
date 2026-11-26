using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.ActiveProject;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Domain.Modules.PlanningQuality.Quality;

namespace BuildZync.Api.Endpoints.ActiveProject;

internal static class QualityIssueHttp
{
    public static IResult ToFailureResult(QualityError error)
    {
        var status = error.Code switch
        {
            QualityErrorCode.ActorNotInScope => StatusCodes.Status403Forbidden,
            QualityErrorCode.TaskNotPublished => StatusCodes.Status409Conflict,
            QualityErrorCode.InvalidIssueState => StatusCodes.Status409Conflict,
            QualityErrorCode.StaleIssueRevision => StatusCodes.Status409Conflict,
            QualityErrorCode.CloseRequiresOwnerPath => StatusCodes.Status409Conflict,
            QualityErrorCode.MilestoneSignOffSeparate => StatusCodes.Status409Conflict,
            QualityErrorCode.NoteRequired => StatusCodes.Status400BadRequest,
            QualityErrorCode.TaskNotFound => StatusCodes.Status404NotFound,
            QualityErrorCode.CrossProjectTaskDenied => StatusCodes.Status403Forbidden,
            QualityErrorCode.CrossProjectEvidenceDenied => StatusCodes.Status403Forbidden,
            QualityErrorCode.UnpublishedEvidenceDenied => StatusCodes.Status409Conflict,
            QualityErrorCode.EvidenceTaskMismatch => StatusCodes.Status409Conflict,
            QualityErrorCode.ObjectKeyDisclosureDenied => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status400BadRequest
        };

        return Results.Json(
            new
            {
                title = "Quality issue rejected",
                status,
                code = error.Code,
                detail = error.Message
            },
            statusCode: status);
    }

    public static TaskQualityIssueReceiptDto ToReceipt(TaskQualityIssueChange change) =>
        new(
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
            change.AuditEvent.EvidenceFileId);

    /// <summary>
    /// Fan-out M6-15 notification intents onto the existing M6-16 outbox after a committed transition.
    /// </summary>
    public static async Task EnqueueNotificationsAsync(
        TaskQualityIssueChange change,
        ActiveProjectSnapshotDto snapshot,
        IChatWorkspace chat,
        CancellationToken cancellationToken = default)
    {
        if (!QualityIssueNotificationService.IsNotificationEligible(change.AuditEvent.EventType))
            return;

        IReadOnlyList<(Guid UserId, Guid ProjectId)> members =
        [
            (snapshot.OwnerUserId, snapshot.ProjectId),
            (snapshot.ContractorPmUserId, snapshot.ProjectId),
            (snapshot.AssignedSupervisorUserId, snapshot.ProjectId)
        ];

        var existing = await chat.ListOutboxAsync(snapshot.ProjectId, cancellationToken);
        var queued = QualityIssueNotificationService.EnqueueForIssueEvent(
            change.AuditEvent,
            members,
            existing,
            DateTimeOffset.UtcNow);

        if (!queued.IsSuccess)
            return;

        foreach (var entry in queued.Value!)
            chat.SaveOutboxEntry(entry);
    }
}
