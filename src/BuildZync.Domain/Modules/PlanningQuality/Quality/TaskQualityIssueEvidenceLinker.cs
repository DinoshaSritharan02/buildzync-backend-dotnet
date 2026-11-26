using BuildZync.Domain.Modules.FieldOperations.Media;

namespace BuildZync.Domain.Modules.PlanningQuality.Quality;

/// <summary>
/// M6-15 evidence references for task-linked quality issues.
/// Reuses M5-02 <see cref="TaskEvidence"/> — no second storage or snag module.
/// </summary>
public static class TaskQualityIssueEvidenceLinker
{
    public const string PurposeOwnerInspection = "owner-inspection";
    public const string PurposeRectification = "rectification-correction";

    /// <summary>
    /// Owner may reference only published evidence on the same project/task when flagging.
    /// </summary>
    public static QualityResult<QualityIssueEvidenceReference> LinkForOwnerInspection(
        TaskQualityIssueState task,
        TaskEvidence evidence,
        DateTimeOffset linkedAt)
    {
        var scope = EnsureSameProjectAndTask(task, evidence, allowRectificationTask: false);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        if (evidence.ReviewState != EvidenceReviewState.Published || evidence.PublishedAt is null)
        {
            return QualityResult<QualityIssueEvidenceReference>.Fail(
                QualityErrorCode.UnpublishedEvidenceDenied,
                "Owner inspection references require published evidence; unpublished media must not leak.");
        }

        return QualityResult<QualityIssueEvidenceReference>.Ok(
            ToReference(evidence, linkedAt, PurposeOwnerInspection));
    }

    /// <summary>
    /// Rectification evidence may attach to the flagged task or its rectification child task
    /// within the same project. Upload/link ≠ publication.
    /// </summary>
    public static QualityResult<QualityIssueEvidenceReference> LinkForRectification(
        TaskQualityIssueState task,
        TaskEvidence evidence,
        DateTimeOffset linkedAt)
    {
        var scope = EnsureSameProjectAndTask(task, evidence, allowRectificationTask: true);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        return QualityResult<QualityIssueEvidenceReference>.Ok(
            ToReference(evidence, linkedAt, PurposeRectification));
    }

    /// <summary>Private object keys must never appear on quality issue DTOs/events.</summary>
    public static QualityResult<object> RejectObjectKeyDisclosure(string? candidateObjectKeyOrUrl) =>
        QualityResult<object>.Fail(
            QualityErrorCode.ObjectKeyDisclosureDenied,
            string.IsNullOrWhiteSpace(candidateObjectKeyOrUrl)
                ? "Private object keys must not be disclosed on quality issue references."
                : $"Refusing to disclose storage key/URL '{candidateObjectKeyOrUrl}' on quality issue references.");

    public static QualityResult<object> EnsureHistoricalReferencePreserved(
        QualityIssueEvidenceReference original,
        QualityIssueEvidenceReference candidateAfterLaterPublish)
    {
        if (original.EvidenceId != candidateAfterLaterPublish.EvidenceId ||
            original.FileAssetId != candidateAfterLaterPublish.FileAssetId ||
            original.EvidenceVersion != candidateAfterLaterPublish.EvidenceVersion)
        {
            return QualityResult<object>.Fail(
                QualityErrorCode.InvalidIssueState,
                "Historical evidence references must not be silently rewritten when a later revision is published.");
        }

        return QualityResult<object>.Ok(new object());
    }

    private static QualityResult<object> EnsureSameProjectAndTask(
        TaskQualityIssueState task,
        TaskEvidence evidence,
        bool allowRectificationTask)
    {
        if (evidence.ProjectId != task.ProjectId)
        {
            return QualityResult<object>.Fail(
                QualityErrorCode.CrossProjectEvidenceDenied,
                $"Evidence '{evidence.Id}' belongs to project '{evidence.ProjectId}', not '{task.ProjectId}'.");
        }

        var allowedTask =
            evidence.TaskId == task.TaskId ||
            (allowRectificationTask &&
             task.RectificationTaskId is Guid rectifyId &&
             evidence.TaskId == rectifyId);

        if (!allowedTask)
        {
            return QualityResult<object>.Fail(
                QualityErrorCode.EvidenceTaskMismatch,
                $"Evidence '{evidence.Id}' task '{evidence.TaskId}' is not linked to issue task '{task.TaskId}'.");
        }

        return QualityResult<object>.Ok(new object());
    }

    private static QualityIssueEvidenceReference ToReference(
        TaskEvidence evidence,
        DateTimeOffset linkedAt,
        string purpose) =>
        new(
            evidence.Id,
            evidence.FileAssetId,
            evidence.TaskId,
            evidence.ProjectId,
            evidence.EvidenceVersion,
            evidence.ReviewState.ToString(),
            linkedAt,
            purpose);

    private static QualityResult<QualityIssueEvidenceReference> Fail(QualityError error) =>
        QualityResult<QualityIssueEvidenceReference>.Fail(error.Code, error.Message);
}
