using System.Globalization;
using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.FieldOperations;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Shared Active Project role-filtered daily report reads and review/detail helpers.
/// </summary>
public static class ActiveProjectDailyReportSharedEndpoints
{
    public static IEndpointRouteBuilder MapSharedDailyReportEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/projects/{projectId:guid}/daily-reports", ListDailyReports)
            .WithName("ListDailyReports")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("List daily reports with role filtering (Owner sees published only).");

        app.MapGet(
                "/v1/projects/{projectId:guid}/daily-reports/{reportIdOrDate}",
                GetDailyReportByIdOrDate)
            .WithName("GetDailyReportByIdOrDate")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Get one daily report by reportId (GUID) or calendar date (YYYY-MM-DD) with role filtering.");

        return app;
    }

    private static async Task<IResult> ListDailyReports(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        OwnerPublishedProjectionPolicy ownerPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        var workspace = services.GetService<IDailyReportWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var reports = await workspace.ListAsync(projectId, gate.Actor!, cancellationToken);
        return Results.Ok(ProjectReports(gate.Actor!, reports, ownerPolicy));
    }

    private static Task<IResult> GetDailyReportByIdOrDate(
        Guid projectId,
        string reportIdOrDate,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        OwnerPublishedProjectionPolicy ownerPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        if (Guid.TryParse(reportIdOrDate, out var reportId))
        {
            return GetDailyReportById(projectId, reportId, httpContext, actorFactory, ownerPolicy, services, cancellationToken);
        }

        if (DateOnly.TryParse(reportIdOrDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var reportDate))
        {
            return GetDailyReportByDate(projectId, reportDate, httpContext, actorFactory, ownerPolicy, services, cancellationToken);
        }

        return Task.FromResult(ActiveProjectHttpHelpers.BadRequest("Expected a valid daily report GUID or YYYY-MM-DD date."));
    }

    private static async Task<IResult> GetDailyReportByDate(
        Guid projectId,
        DateOnly reportDate,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        OwnerPublishedProjectionPolicy ownerPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        var workspace = services.GetService<IDailyReportWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var report = await workspace.GetByDateAsync(projectId, reportDate, gate.Actor!, cancellationToken);
        if (report is null)
            return Results.NotFound();

        var projected = ProjectReports(gate.Actor!, [report], ownerPolicy);
        return projected.Count == 0 ? Results.NotFound() : Results.Ok(projected[0]);
    }

    private static async Task<IResult> GetDailyReportById(
        Guid projectId,
        Guid reportId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        OwnerPublishedProjectionPolicy ownerPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        var workspace = services.GetService<IDailyReportWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var report = await workspace.GetByIdAsync(projectId, reportId, gate.Actor!, cancellationToken);
        if (report is null)
            return Results.NotFound();

        var projected = ProjectReports(gate.Actor!, [report], ownerPolicy);
        return projected.Count == 0 ? Results.NotFound() : Results.Ok(projected[0]);
    }

    private static IReadOnlyList<object> ProjectReports(
        ActorContext actor,
        IReadOnlyList<DailySiteReport> reports,
        OwnerPublishedProjectionPolicy ownerPolicy)
    {
        if (actor.Role == ActorRole.ProjectOwner)
        {
            return reports
                .Select(r => ownerPolicy.ProjectDailyReport(actor, ToOwnerSource(r)))
                .Where(dto => dto is not null)
                .Select(dto => (object)dto!)
                .ToList();
        }

        return reports
            .Select(r => (object)ToDetail(r))
            .ToList();
    }

    private static OwnerDailyReportSource ToOwnerSource(DailySiteReport report) =>
        new(
            report.Id,
            report.ProjectId,
            report.ReportDate,
            report.SummaryOfWork,
            report.LabourHeadcount,
            report.Status,
            report.PublishedAt,
            PmInternalNotes: null);

    internal static DailyReportDetailDto ToDetail(DailySiteReport report) =>
        new(
            report.Id,
            report.ProjectId,
            report.ReportDate,
            report.Status.ToString(),
            report.SummaryOfWork,
            report.LabourHeadcount,
            report.RowVersion,
            report.PublishedAt,
            report.ReturnReason);

    internal static async Task<(
        ActorContext? Actor,
        DailySiteReport? Report,
        IDailyReportWorkspace? Workspace,
        IResult? Error)> ResolveSupervisorReportAsync(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        Guid projectId,
        Guid reportId,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return (null, null, null, gate.Error);

        if (gate.Actor!.Role != ActorRole.SiteSupervisor)
        {
            return (null, null, null, ActiveProjectHttpHelpers.Forbidden(
                "Only the assigned Site Supervisor may edit or submit daily report drafts."));
        }

        var workspace = services.GetService<IDailyReportWorkspace>();
        if (workspace is null)
            return (null, null, null, ActiveProjectHttpHelpers.Unavailable());

        var report = await workspace.GetByIdAsync(projectId, reportId, gate.Actor, cancellationToken);
        if (report is null)
            return (null, null, null, Results.NotFound());

        return (gate.Actor, report, workspace, null);
    }

    internal static async Task<(
        ActorContext? Actor,
        DailySiteReport? Report,
        IDailyReportWorkspace? Workspace,
        IResult? Error)> ResolvePmReportAsync(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        Guid projectId,
        Guid reportId,
        DailyReportVersionedRequest? request,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return (null, null, null, gate.Error);

        if (gate.Actor!.Role != ActorRole.ContractorPm)
        {
            return (null, null, null, ActiveProjectHttpHelpers.Forbidden(
                "Only the Contractor PM may approve/publish daily reports."));
        }

        if (request is null)
            return (null, null, null, ActiveProjectHttpHelpers.BadRequest("expectedRowVersion is required."));

        var workspace = services.GetService<IDailyReportWorkspace>();
        if (workspace is null)
            return (null, null, null, ActiveProjectHttpHelpers.Unavailable());

        var report = await workspace.GetByIdAsync(projectId, reportId, gate.Actor, cancellationToken);
        if (report is null)
            return (null, null, null, Results.NotFound());

        return (gate.Actor, report, workspace, null);
    }

    internal static IResult PersistReview(
        IDailyReportWorkspace workspace,
        FieldOperationsResult<DailyReportReviewChange> result)
    {
        if (!result.IsSuccess)
        {
            var status = result.Error!.Code switch
            {
                FieldOperationsErrorCode.ActorNotInScope => StatusCodes.Status403Forbidden,
                FieldOperationsErrorCode.StaleReportVersion => StatusCodes.Status409Conflict,
                FieldOperationsErrorCode.ReviewedNotPublished => StatusCodes.Status409Conflict,
                FieldOperationsErrorCode.InvalidReportState => StatusCodes.Status409Conflict,
                _ => StatusCodes.Status400BadRequest
            };

            return ActiveProjectHttpHelpers.DomainError(
                "Daily report review rejected",
                status,
                result.Error.Code.ToString(),
                result.Error.Message);
        }

        workspace.Save(result.Value!.Report);
        var report = result.Value.Report;
        return Results.Ok(new DailyReportReviewReceiptDto(
            report.Id,
            report.ProjectId,
            report.Status.ToString(),
            report.RowVersion,
            report.PublishedAt,
            result.Value.AuditEvent.EventType.ToString()));
    }

    internal static IResult FieldFailure(FieldOperationsError error)
    {
        var status = error.Code switch
        {
            FieldOperationsErrorCode.ActorNotInScope => StatusCodes.Status403Forbidden,
            FieldOperationsErrorCode.StaleReportVersion => StatusCodes.Status409Conflict,
            FieldOperationsErrorCode.InvalidReportState => StatusCodes.Status409Conflict,
            FieldOperationsErrorCode.HeadcountMismatch => StatusCodes.Status409Conflict,
            FieldOperationsErrorCode.DuplicateAttendance => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };

        return ActiveProjectHttpHelpers.DomainError(
            "Daily report mutation rejected",
            status,
            error.Code.ToString(),
            error.Message);
    }
}
