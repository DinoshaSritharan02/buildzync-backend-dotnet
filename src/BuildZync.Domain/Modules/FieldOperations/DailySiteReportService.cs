using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.FieldOperations;

/// <summary>Auth-independent daily log draft/submit (M5-01).</summary>
public static class DailySiteReportService
{
    public static FieldOperationsResult<DailySiteReport> CreateDraft(
        ActorContext actor,
        Guid projectId,
        DateOnly reportDate,
        WeatherCondition weather,
        DateTimeOffset createdAt,
        Guid? reportId = null)
    {
        var scope = FieldActorScopePolicy.EnsureAssignedSupervisor(actor, projectId);
        if (!scope.IsSuccess)
            return FieldOperationsResult<DailySiteReport>.Fail(scope.Error!.Code, scope.Error.Message);

        var draft = new DailySiteReport(
            reportId ?? Guid.NewGuid(),
            projectId,
            reportDate,
            actor.UserId,
            DailyReportStatus.Draft,
            weather,
            SummaryOfWork: string.Empty,
            LabourHeadcount: 0,
            VersionNo: 1,
            createdAt);

        return FieldOperationsResult<DailySiteReport>.Ok(draft);
    }

    public static FieldOperationsResult<DailySiteReport> UpdateDraft(
        ActorContext actor,
        DailySiteReport report,
        string summaryOfWork,
        int labourHeadcount,
        WeatherCondition? weather = null,
        string? machineryOnSite = null,
        string? deliveriesReceived = null,
        string? delaysOrStoppages = null,
        string? safetyIncidents = null)
    {
        var scope = FieldActorScopePolicy.EnsureAssignedSupervisor(actor, report.ProjectId);
        if (!scope.IsSuccess)
            return FieldOperationsResult<DailySiteReport>.Fail(scope.Error!.Code, scope.Error.Message);

        if (report.SiteSupervisorUserId != actor.UserId)
        {
            return FieldOperationsResult<DailySiteReport>.Fail(
                FieldOperationsErrorCode.ActorNotInScope,
                "Only the authoring Supervisor may edit this draft.");
        }

        if (report.Status != DailyReportStatus.Draft)
        {
            return FieldOperationsResult<DailySiteReport>.Fail(
                FieldOperationsErrorCode.InvalidReportState,
                $"Report '{report.Id}' is {report.Status}; only Draft can be updated in M5-01.");
        }

        if (labourHeadcount < 0)
        {
            return FieldOperationsResult<DailySiteReport>.Fail(
                FieldOperationsErrorCode.ValidationFailed,
                "labour_headcount cannot be negative.");
        }

        var updated = report with
        {
            SummaryOfWork = summaryOfWork?.Trim() ?? string.Empty,
            LabourHeadcount = labourHeadcount,
            WeatherCondition = weather ?? report.WeatherCondition,
            MachineryOnSite = machineryOnSite,
            DeliveriesReceived = deliveriesReceived,
            DelaysOrStoppages = delaysOrStoppages,
            SafetyIncidents = safetyIncidents
        };

        return FieldOperationsResult<DailySiteReport>.Ok(updated);
    }

    public static FieldOperationsResult<DailySiteReport> Submit(
        ActorContext actor,
        DailySiteReport report,
        DateTimeOffset submittedAt,
        IReadOnlyList<AttendanceRecord>? attendanceForDay = null,
        bool requireHeadcountMatch = true)
    {
        var scope = FieldActorScopePolicy.EnsureAssignedSupervisor(actor, report.ProjectId);
        if (!scope.IsSuccess)
            return FieldOperationsResult<DailySiteReport>.Fail(scope.Error!.Code, scope.Error.Message);

        if (report.SiteSupervisorUserId != actor.UserId)
        {
            return FieldOperationsResult<DailySiteReport>.Fail(
                FieldOperationsErrorCode.ActorNotInScope,
                "Only the authoring Supervisor may submit this report.");
        }

        if (report.Status != DailyReportStatus.Draft)
        {
            return FieldOperationsResult<DailySiteReport>.Fail(
                FieldOperationsErrorCode.InvalidReportState,
                $"Report '{report.Id}' is {report.Status}; expected Draft.");
        }

        if (string.IsNullOrWhiteSpace(report.SummaryOfWork))
        {
            return FieldOperationsResult<DailySiteReport>.Fail(
                FieldOperationsErrorCode.ValidationFailed,
                "summary_of_work is required before submit.");
        }

        if (report.LabourHeadcount < 0)
        {
            return FieldOperationsResult<DailySiteReport>.Fail(
                FieldOperationsErrorCode.ValidationFailed,
                "labour_headcount cannot be negative.");
        }

        if (requireHeadcountMatch && attendanceForDay is not null)
        {
            var present = AttendanceService.CountPresent(
                report.ProjectId, report.ReportDate, attendanceForDay);

            if (present != report.LabourHeadcount)
            {
                return FieldOperationsResult<DailySiteReport>.Fail(
                    FieldOperationsErrorCode.HeadcountMismatch,
                    $"labour_headcount {report.LabourHeadcount} does not match present attendance count {present}.");
            }
        }

        var submitted = report with
        {
            Status = DailyReportStatus.Submitted,
            SubmittedAt = submittedAt,
            RowVersion = report.RowVersion + 1
        };

        return FieldOperationsResult<DailySiteReport>.Ok(submitted);
    }
}
