using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.PlanningQuality.Quality;

/// <summary>
/// M5-05 task-linked Flag Issue → assign/rectify → re-publish → Owner re-inspection.
/// No standalone snag module; issue closes only via Owner accept path.
/// </summary>
public static class TaskQualityIssueService
{
    public static QualityResult<object> RejectStandaloneSnagModule() =>
        QualityResult<object>.Fail(
            QualityErrorCode.StandaloneSnagDenied,
            "Standalone Snag List /site-concerns module is out of scope. Use task-linked Flag Issue only.");

    public static QualityResult<TaskQualityIssueChange> FlagIssue(
        ActorContext owner,
        TaskQualityIssueState task,
        string issueNote,
        DateTimeOffset flaggedAt,
        Guid? eventId = null)
    {
        var scope = EnsureOwner(owner, task.ProjectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        if (!task.PublishedToOwner)
        {
            return QualityResult<TaskQualityIssueChange>.Fail(
                QualityErrorCode.TaskNotPublished,
                "Owner can flag issues only on published tasks.");
        }

        if (task.IssueStatus is OwnerIssueStatus.Flagged or OwnerIssueStatus.Rectifying)
        {
            return QualityResult<TaskQualityIssueChange>.Fail(
                QualityErrorCode.InvalidIssueState,
                $"Task '{task.TaskId}' already has an open issue ({task.IssueStatus}).");
        }

        if (string.IsNullOrWhiteSpace(issueNote))
        {
            return QualityResult<TaskQualityIssueChange>.Fail(
                QualityErrorCode.NoteRequired,
                "issue_note is required when flagging a task issue.");
        }

        var round = task.RoundNo + 1;
        var next = task with
        {
            IssueStatus = OwnerIssueStatus.Flagged,
            RoundNo = round,
            OwnerAccepted = false,
            RectificationTaskId = null,
            RectificationEvidenceRepublished = false,
            FlaggedAt = flaggedAt,
            LatestIssueNote = issueNote.Trim()
        };

        return Ok(next, owner.UserId, TaskDefectEventType.Flagged, flaggedAt, next.LatestIssueNote, null, null, eventId);
    }

    public static QualityResult<TaskQualityIssueChange> AssignRectification(
        ActorContext pm,
        TaskQualityIssueState task,
        Guid rectificationTaskId,
        DateTimeOffset assignedAt,
        Guid? eventId = null)
    {
        var scope = EnsurePm(pm, task.ProjectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        if (task.IssueStatus != OwnerIssueStatus.Flagged)
        {
            return QualityResult<TaskQualityIssueChange>.Fail(
                QualityErrorCode.InvalidIssueState,
                $"Assign rectification requires Flagged status, was {task.IssueStatus}.");
        }

        if (rectificationTaskId == task.TaskId)
        {
            return QualityResult<TaskQualityIssueChange>.Fail(
                QualityErrorCode.InvalidIssueState,
                "rectification_task_id must be a distinct remediation task linked to the flagged task.");
        }

        var next = task with
        {
            IssueStatus = OwnerIssueStatus.Rectifying,
            RectificationTaskId = rectificationTaskId,
            RectificationEvidenceRepublished = false
        };

        return Ok(next, pm.UserId, TaskDefectEventType.Assigned, assignedAt, task.LatestIssueNote,
            rectificationTaskId, null, eventId);
    }

    public static QualityResult<TaskQualityIssueChange> MarkRectified(
        ActorContext actor,
        TaskQualityIssueState task,
        Guid? evidenceFileId,
        DateTimeOffset rectifiedAt,
        Guid? eventId = null)
    {
        if (actor.Role is not (ActorRole.SiteSupervisor or ActorRole.ContractorPm) ||
            !actor.IsAssignedTo(task.ProjectId))
        {
            return QualityResult<TaskQualityIssueChange>.Fail(
                QualityErrorCode.ActorNotInScope,
                "Only assigned Supervisor/PM may mark rectification complete.");
        }

        if (task.IssueStatus != OwnerIssueStatus.Rectifying)
        {
            return QualityResult<TaskQualityIssueChange>.Fail(
                QualityErrorCode.InvalidIssueState,
                $"MarkRectified requires Rectifying status, was {task.IssueStatus}.");
        }

        // Still open until Owner re-inspects — do not auto-resolve.
        var next = task with { RectificationEvidenceRepublished = false };

        return Ok(next, actor.UserId, TaskDefectEventType.Rectified, rectifiedAt, task.LatestIssueNote,
            task.RectificationTaskId, evidenceFileId, eventId);
    }

    public static QualityResult<TaskQualityIssueChange> RepublishForReinspection(
        ActorContext pm,
        TaskQualityIssueState task,
        DateTimeOffset republishedAt,
        Guid? eventId = null)
    {
        var scope = EnsurePm(pm, task.ProjectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        if (task.IssueStatus != OwnerIssueStatus.Rectifying)
        {
            return QualityResult<TaskQualityIssueChange>.Fail(
                QualityErrorCode.InvalidIssueState,
                $"Re-publish requires Rectifying status, was {task.IssueStatus}.");
        }

        var next = task with
        {
            RectificationEvidenceRepublished = true,
            PublishedToOwner = true
        };

        return Ok(next, pm.UserId, TaskDefectEventType.Republished, republishedAt, task.LatestIssueNote,
            task.RectificationTaskId, null, eventId);
    }

    public static QualityResult<TaskQualityIssueChange> OwnerAcceptResolution(
        ActorContext owner,
        TaskQualityIssueState task,
        DateTimeOffset acceptedAt,
        Guid? eventId = null)
    {
        var scope = EnsureOwner(owner, task.ProjectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        if (task.IssueStatus != OwnerIssueStatus.Rectifying || !task.RectificationEvidenceRepublished)
        {
            return QualityResult<TaskQualityIssueChange>.Fail(
                QualityErrorCode.InvalidIssueState,
                "Owner can resolve only after rectification evidence has been re-published for re-inspection.");
        }

        var next = task with
        {
            IssueStatus = OwnerIssueStatus.Resolved,
            OwnerAccepted = true,
            RectificationEvidenceRepublished = true
        };

        return Ok(next, owner.UserId, TaskDefectEventType.Resolved, acceptedAt, task.LatestIssueNote,
            task.RectificationTaskId, null, eventId);
    }

    public static QualityResult<TaskQualityIssueChange> OwnerReopen(
        ActorContext owner,
        TaskQualityIssueState task,
        string issueNote,
        DateTimeOffset reopenedAt,
        Guid? eventId = null)
    {
        var scope = EnsureOwner(owner, task.ProjectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        if (task.IssueStatus != OwnerIssueStatus.Rectifying || !task.RectificationEvidenceRepublished)
        {
            return QualityResult<TaskQualityIssueChange>.Fail(
                QualityErrorCode.InvalidIssueState,
                "Owner re-open applies after re-published rectification during re-inspection.");
        }

        if (string.IsNullOrWhiteSpace(issueNote))
        {
            return QualityResult<TaskQualityIssueChange>.Fail(
                QualityErrorCode.NoteRequired,
                "issue_note is required when reopening a task issue.");
        }

        var next = task with
        {
            IssueStatus = OwnerIssueStatus.Flagged,
            RoundNo = task.RoundNo + 1,
            OwnerAccepted = false,
            RectificationTaskId = null,
            RectificationEvidenceRepublished = false,
            FlaggedAt = reopenedAt,
            LatestIssueNote = issueNote.Trim()
        };

        return Ok(next, owner.UserId, TaskDefectEventType.Reopened, reopenedAt, next.LatestIssueNote, null, null, eventId);
    }

    /// <summary>Issues cannot be closed by milestone sign-off — Owner path only.</summary>
    public static QualityResult<TaskQualityIssueState> RejectCloseViaMilestoneSignOff(
        TaskQualityIssueState task) =>
        QualityResult<TaskQualityIssueState>.Fail(
            QualityErrorCode.CloseRequiresOwnerPath,
            $"Issue on task '{task.TaskId}' cannot be closed by milestone sign-off; Owner accept/re-inspect path required.");

    private static QualityResult<ActorContext> EnsureOwner(ActorContext actor, Guid projectId)
    {
        if (actor.Role != ActorRole.ProjectOwner || !actor.IsAssignedTo(projectId))
        {
            return QualityResult<ActorContext>.Fail(
                QualityErrorCode.ActorNotInScope,
                $"Owner assignment required for project '{projectId}'.");
        }

        return QualityResult<ActorContext>.Ok(actor);
    }

    private static QualityResult<ActorContext> EnsurePm(ActorContext actor, Guid projectId)
    {
        if (actor.Role != ActorRole.ContractorPm || !actor.IsAssignedTo(projectId))
        {
            return QualityResult<ActorContext>.Fail(
                QualityErrorCode.ActorNotInScope,
                $"PM assignment required for project '{projectId}'.");
        }

        return QualityResult<ActorContext>.Ok(actor);
    }

    private static QualityResult<TaskQualityIssueChange> Ok(
        TaskQualityIssueState next,
        Guid actorUserId,
        TaskDefectEventType eventType,
        DateTimeOffset at,
        string? note,
        Guid? rectificationTaskId,
        Guid? evidenceFileId,
        Guid? eventId) =>
        QualityResult<TaskQualityIssueChange>.Ok(
            new TaskQualityIssueChange(
                next,
                new TaskDefectEvent(
                    eventId ?? Guid.NewGuid(),
                    next.TaskId,
                    next.ProjectId,
                    next.RoundNo,
                    eventType,
                    actorUserId,
                    at,
                    note,
                    rectificationTaskId,
                    evidenceFileId)));

    private static QualityResult<TaskQualityIssueChange> Fail(QualityError error) =>
        QualityResult<TaskQualityIssueChange>.Fail(error.Code, error.Message);
}
