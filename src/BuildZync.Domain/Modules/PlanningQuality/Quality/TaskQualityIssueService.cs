using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations.Media;

namespace BuildZync.Domain.Modules.PlanningQuality.Quality;

/// <summary>
/// M5-05 task-linked Flag Issue → assign/rectify → re-publish → Owner re-inspection.
/// M6-15 evidence/notification reference hooks — no standalone snag module.
/// Issue closes only via Owner accept path. PM publish ≠ Owner accept.
/// </summary>
public static class TaskQualityIssueService
{
    public static QualityResult<object> RejectStandaloneSnagModule() =>
        QualityResult<object>.Fail(
            QualityErrorCode.StandaloneSnagDenied,
            "Standalone Snag List /site-concerns module is out of scope. Use task-linked Flag Issue only.");

    public static QualityResult<object> RejectAiAutoAccept() =>
        QualityResult<object>.Fail(
            QualityErrorCode.AiAutoAcceptDenied,
            "AI must not automatically accept, close, or sign off quality issues.");

    /// <summary>
    /// Bind an issue state to an existing WBS task in the correct project (M6-15 / QI-01..03).
    /// </summary>
    public static QualityResult<TaskQualityIssueState> BindToExistingTask(
        Guid taskId,
        Guid projectId,
        Guid milestoneId,
        Guid? knownTaskProjectId,
        bool publishedToOwner = true,
        bool ownerAccepted = false)
    {
        if (knownTaskProjectId is null)
        {
            return QualityResult<TaskQualityIssueState>.Fail(
                QualityErrorCode.TaskNotFound,
                $"Task '{taskId}' does not exist; quality issues require an existing WBS task.");
        }

        if (knownTaskProjectId.Value != projectId)
        {
            return QualityResult<TaskQualityIssueState>.Fail(
                QualityErrorCode.CrossProjectTaskDenied,
                $"Task '{taskId}' belongs to project '{knownTaskProjectId}', not '{projectId}'.");
        }

        return QualityResult<TaskQualityIssueState>.Ok(
            TaskQualityIssueState.Healthy(
                taskId, projectId, milestoneId, publishedToOwner, ownerAccepted));
    }

    public static QualityResult<TaskQualityIssueChange> FlagIssue(
        ActorContext owner,
        TaskQualityIssueState task,
        string issueNote,
        DateTimeOffset flaggedAt,
        Guid? eventId = null,
        TaskEvidence? inspectedEvidence = null)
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

        Guid? evidenceFileId = null;
        if (inspectedEvidence is not null)
        {
            var link = TaskQualityIssueEvidenceLinker.LinkForOwnerInspection(
                task, inspectedEvidence, flaggedAt);
            if (!link.IsSuccess)
                return Fail(link.Error!);

            evidenceFileId = link.Value!.FileAssetId;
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

        return Ok(next, owner.UserId, TaskDefectEventType.Flagged, flaggedAt, next.LatestIssueNote,
            null, evidenceFileId, eventId);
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
        Guid? eventId = null,
        TaskEvidence? correctiveEvidence = null)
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

        Guid? linkedFileId = evidenceFileId;
        if (correctiveEvidence is not null)
        {
            var link = TaskQualityIssueEvidenceLinker.LinkForRectification(
                task, correctiveEvidence, rectifiedAt);
            if (!link.IsSuccess)
                return Fail(link.Error!);

            linkedFileId = link.Value!.FileAssetId;
        }

        // Still open until Owner re-inspects — do not auto-resolve. Upload ≠ publish.
        var next = task with { RectificationEvidenceRepublished = false };

        return Ok(next, actor.UserId, TaskDefectEventType.Rectified, rectifiedAt, task.LatestIssueNote,
            task.RectificationTaskId, linkedFileId, eventId);
    }

    public static QualityResult<TaskQualityIssueChange> RepublishForReinspection(
        ActorContext pm,
        TaskQualityIssueState task,
        DateTimeOffset republishedAt,
        Guid? eventId = null,
        int? expectedRoundNo = null)
    {
        var scope = EnsurePm(pm, task.ProjectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        var stale = EnsureExpectedRound(task, expectedRoundNo);
        if (!stale.IsSuccess)
            return Fail(stale.Error!);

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
        Guid? eventId = null,
        int? expectedRoundNo = null)
    {
        var scope = EnsureOwner(owner, task.ProjectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        var stale = EnsureExpectedRound(task, expectedRoundNo);
        if (!stale.IsSuccess)
            return Fail(stale.Error!);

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
        Guid? eventId = null,
        int? expectedRoundNo = null)
    {
        var scope = EnsureOwner(owner, task.ProjectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        var stale = EnsureExpectedRound(task, expectedRoundNo);
        if (!stale.IsSuccess)
            return Fail(stale.Error!);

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

        return Ok(next, owner.UserId, TaskDefectEventType.Reopened, reopenedAt, next.LatestIssueNote,
            null, null, eventId);
    }

    /// <summary>Issues cannot be closed by milestone sign-off — Owner path only.</summary>
    public static QualityResult<TaskQualityIssueState> RejectCloseViaMilestoneSignOff(
        TaskQualityIssueState task) =>
        QualityResult<TaskQualityIssueState>.Fail(
            QualityErrorCode.CloseRequiresOwnerPath,
            $"Issue on task '{task.TaskId}' cannot be closed by milestone sign-off; Owner accept/re-inspect path required.");

    private static QualityResult<object> EnsureExpectedRound(
        TaskQualityIssueState task,
        int? expectedRoundNo)
    {
        if (expectedRoundNo is int expected && expected != task.RoundNo)
        {
            return QualityResult<object>.Fail(
                QualityErrorCode.StaleIssueRevision,
                $"Stale issue revision: expected round {expected}, actual {task.RoundNo}.");
        }

        return QualityResult<object>.Ok(new object());
    }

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
