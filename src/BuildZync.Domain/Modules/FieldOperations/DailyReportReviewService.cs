using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.FieldOperations;

/// <summary>
/// M5-03 PM review/return/publish state machine for daily reports.
/// Reviewed ≠ Published — publish is an explicit second step.
/// </summary>
public static class DailyReportReviewService
{
    public static FieldOperationsResult<DailyReportReviewChange> BeginReview(
        ActorContext pm,
        DailySiteReport report,
        long expectedRowVersion,
        DateTimeOffset occurredAt,
        Guid? eventId = null)
    {
        var scope = FieldActorScopePolicy.EnsureAssignedPm(pm, report.ProjectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        var version = EnsureRowVersion(report, expectedRowVersion);
        if (!version.IsSuccess)
            return Fail(version.Error!);

        if (report.Status is not (DailyReportStatus.Submitted or DailyReportStatus.UnderReview))
        {
            return FieldOperationsResult<DailyReportReviewChange>.Fail(
                FieldOperationsErrorCode.InvalidReportState,
                $"Cannot begin review from status {report.Status}.");
        }

        if (report.Status == DailyReportStatus.UnderReview)
        {
            return FieldOperationsResult<DailyReportReviewChange>.Fail(
                FieldOperationsErrorCode.InvalidReportState,
                "Report is already UnderReview.");
        }

        var next = report with
        {
            Status = DailyReportStatus.UnderReview,
            RowVersion = report.RowVersion + 1
        };

        return Ok(next, pm.UserId, DailyReportReviewEventType.BeginReview,
            report.Status, DailyReportStatus.UnderReview, occurredAt, null, eventId);
    }

    public static FieldOperationsResult<DailyReportReviewChange> ReturnToSupervisor(
        ActorContext pm,
        DailySiteReport report,
        string returnReason,
        long expectedRowVersion,
        DateTimeOffset occurredAt,
        Guid? eventId = null)
    {
        var scope = FieldActorScopePolicy.EnsureAssignedPm(pm, report.ProjectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        var version = EnsureRowVersion(report, expectedRowVersion);
        if (!version.IsSuccess)
            return Fail(version.Error!);

        if (report.Status is not (DailyReportStatus.Submitted or DailyReportStatus.UnderReview))
        {
            return FieldOperationsResult<DailyReportReviewChange>.Fail(
                FieldOperationsErrorCode.InvalidReportState,
                $"Cannot return report from status {report.Status}.");
        }

        if (string.IsNullOrWhiteSpace(returnReason))
        {
            return FieldOperationsResult<DailyReportReviewChange>.Fail(
                FieldOperationsErrorCode.ReturnReasonRequired,
                "return_reason is mandatory when returning a daily report.");
        }

        var next = report with
        {
            Status = DailyReportStatus.Returned,
            ReturnReason = returnReason.Trim(),
            RowVersion = report.RowVersion + 1
        };

        return Ok(next, pm.UserId, DailyReportReviewEventType.Returned,
            report.Status, DailyReportStatus.Returned, occurredAt, next.ReturnReason, eventId);
    }

    public static FieldOperationsResult<DailyReportReviewChange> MarkReviewed(
        ActorContext pm,
        DailySiteReport report,
        long expectedRowVersion,
        DateTimeOffset occurredAt,
        Guid? eventId = null)
    {
        var scope = FieldActorScopePolicy.EnsureAssignedPm(pm, report.ProjectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        var version = EnsureRowVersion(report, expectedRowVersion);
        if (!version.IsSuccess)
            return Fail(version.Error!);

        if (report.Status is not (DailyReportStatus.Submitted or DailyReportStatus.UnderReview))
        {
            return FieldOperationsResult<DailyReportReviewChange>.Fail(
                FieldOperationsErrorCode.InvalidReportState,
                $"Cannot mark reviewed from status {report.Status}.");
        }

        var next = report with
        {
            Status = DailyReportStatus.Reviewed,
            ReviewedByPmUserId = pm.UserId,
            ReviewedAt = occurredAt,
            // Explicitly NOT published — Reviewed != Published
            PublishedAt = null,
            PublishedByPmUserId = null,
            RowVersion = report.RowVersion + 1
        };

        return Ok(next, pm.UserId, DailyReportReviewEventType.Reviewed,
            report.Status, DailyReportStatus.Reviewed, occurredAt, null, eventId);
    }

    public static FieldOperationsResult<DailyReportReviewChange> Publish(
        ActorContext pm,
        DailySiteReport report,
        long expectedRowVersion,
        DateTimeOffset occurredAt,
        Guid? eventId = null)
    {
        var scope = FieldActorScopePolicy.EnsureAssignedPm(pm, report.ProjectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        var version = EnsureRowVersion(report, expectedRowVersion);
        if (!version.IsSuccess)
            return Fail(version.Error!);

        if (report.Status != DailyReportStatus.Reviewed)
        {
            // Guardrail: Reviewed != Published — cannot publish directly from Submitted/UnderReview
            return FieldOperationsResult<DailyReportReviewChange>.Fail(
                report.Status == DailyReportStatus.Submitted || report.Status == DailyReportStatus.UnderReview
                    ? FieldOperationsErrorCode.ReviewedNotPublished
                    : FieldOperationsErrorCode.InvalidReportState,
                report.Status == DailyReportStatus.Submitted || report.Status == DailyReportStatus.UnderReview
                    ? "Reviewed != Published: mark Reviewed before Publish."
                    : $"Cannot publish from status {report.Status}.");
        }

        var next = report with
        {
            Status = DailyReportStatus.Published,
            PublishedByPmUserId = pm.UserId,
            PublishedAt = occurredAt,
            RowVersion = report.RowVersion + 1
        };

        return Ok(next, pm.UserId, DailyReportReviewEventType.Published,
            report.Status, DailyReportStatus.Published, occurredAt, null, eventId);
    }

    /// <summary>
    /// After Return, Supervisor opens an immutable-preserving correction draft (version_no + 1).
    /// </summary>
    public static FieldOperationsResult<DailySiteReport> OpenCorrectionDraft(
        ActorContext supervisor,
        DailySiteReport returnedReport,
        DateTimeOffset createdAt,
        Guid? correctionReportId = null)
    {
        var scope = FieldActorScopePolicy.EnsureAssignedSupervisor(supervisor, returnedReport.ProjectId);
        if (!scope.IsSuccess)
            return FieldOperationsResult<DailySiteReport>.Fail(scope.Error!.Code, scope.Error.Message);

        if (returnedReport.SiteSupervisorUserId != supervisor.UserId)
        {
            return FieldOperationsResult<DailySiteReport>.Fail(
                FieldOperationsErrorCode.ActorNotInScope,
                "Only the authoring Supervisor may open a correction draft.");
        }

        if (returnedReport.Status != DailyReportStatus.Returned)
        {
            return FieldOperationsResult<DailySiteReport>.Fail(
                FieldOperationsErrorCode.InvalidReportState,
                $"Correction draft requires Returned status, was {returnedReport.Status}.");
        }

        var draft = returnedReport with
        {
            Id = correctionReportId ?? Guid.NewGuid(),
            Status = DailyReportStatus.Draft,
            VersionNo = returnedReport.VersionNo + 1,
            CreatedAt = createdAt,
            SubmittedAt = null,
            ReviewedByPmUserId = null,
            ReviewedAt = null,
            PublishedByPmUserId = null,
            PublishedAt = null,
            ReturnReason = null,
            RowVersion = 1
        };

        return FieldOperationsResult<DailySiteReport>.Ok(draft);
    }

    private static FieldOperationsResult<DailySiteReport> EnsureRowVersion(
        DailySiteReport report,
        long expectedRowVersion)
    {
        if (expectedRowVersion != report.RowVersion)
        {
            return FieldOperationsResult<DailySiteReport>.Fail(
                FieldOperationsErrorCode.StaleReportVersion,
                $"Stale report version: expected row_version {expectedRowVersion}, actual {report.RowVersion}.");
        }

        return FieldOperationsResult<DailySiteReport>.Ok(report);
    }

    private static FieldOperationsResult<DailyReportReviewChange> Ok(
        DailySiteReport next,
        Guid actorUserId,
        DailyReportReviewEventType eventType,
        DailyReportStatus from,
        DailyReportStatus to,
        DateTimeOffset occurredAt,
        string? reason,
        Guid? eventId) =>
        FieldOperationsResult<DailyReportReviewChange>.Ok(
            new DailyReportReviewChange(
                next,
                new DailyReportReviewEvent(
                    eventId ?? Guid.NewGuid(),
                    next.Id,
                    actorUserId,
                    eventType,
                    from,
                    to,
                    occurredAt,
                    reason,
                    next.VersionNo)));

    private static FieldOperationsResult<DailyReportReviewChange> Fail(FieldOperationsError error) =>
        FieldOperationsResult<DailyReportReviewChange>.Fail(error.Code, error.Message);
}
