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
            QualityErrorCode.NoteRequired => StatusCodes.Status400BadRequest,
            QualityErrorCode.TaskNotFound => StatusCodes.Status404NotFound,
            QualityErrorCode.CrossProjectTaskDenied => StatusCodes.Status403Forbidden,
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
}
