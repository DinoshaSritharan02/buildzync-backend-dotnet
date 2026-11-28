using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.FieldOperations;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Batch-4/6 daily report HTTP: role-filtered reads, Supervisor draft/submit, PM approve/publish/return
/// (Reviewed ≠ Published).
/// </summary>
public static class ActiveProjectDailyReportEndpoints
{
    public static IEndpointRouteBuilder MapActiveProjectDailyReportEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/projects/{projectId:guid}/daily-reports", ListDailyReports)
            .WithName("ListDailyReports")
            .WithTags("ActiveProject-Shared")
            .WithSummary("List daily reports with role filtering (Owner sees published only).");

        app.MapGet("/v1/projects/{projectId:guid}/daily-reports/{reportDate}", GetDailyReportByDate)
            .WithName("GetDailyReportByDate")
            .WithTags("ActiveProject-Shared")
            .WithSummary("Get daily report for a calendar date with role filtering.");

        app.MapGet(
                "/v1/projects/{projectId:guid}/daily-reports/{reportId:guid}",
                GetDailyReportById)
            .WithName("GetDailyReportById")
            .WithTags("ActiveProject-Shared")
            .WithSummary("Get one daily report by id with role filtering.");

        app.MapPost(
                "/v1/supervisor/projects/{projectId:guid}/daily-reports/drafts",
                CreateDailyReportDraft)
            .WithName("CreateDailyReportDraft")
            .WithTags("ActiveProject-Supervisor")
            .WithSummary("Supervisor creates a daily report draft (does not submit).");

        app.MapPost(
                "/v1/supervisor/projects/{projectId:guid}/daily-reports",
                CreateDailyReportDraft)
            .WithName("CreateDailyReport")
            .WithTags("ActiveProject-Supervisor")
            .WithSummary("Supervisor creates daily report draft (register synonym of /drafts).");

        app.MapMethods(
                "/v1/supervisor/projects/{projectId:guid}/daily-reports/{reportId:guid}",
                ["PATCH"],
                UpdateDailyReportDraft)
            .WithName("UpdateDailyReportDraft")
            .WithTags("ActiveProject-Supervisor")
            .WithSummary("Supervisor updates a Draft daily report before submit.");

        app.MapPost(
                "/v1/supervisor/projects/{projectId:guid}/daily-reports/{reportId:guid}/submit",
                SubmitDailyReport)
            .WithName("SubmitDailyReport")
            .WithTags("ActiveProject-Supervisor")
            .WithSummary("Supervisor submits a Draft daily report for PM review.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/daily-reports/{reportId:guid}/begin-review",
                BeginDailyReportReview)
            .WithName("BeginDailyReportReview")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM begins review of a Submitted daily report (moves to UnderReview).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/daily-reports/{reportId:guid}/approve",
                ApproveDailyReport)
            .WithName("ApproveDailyReport")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM marks daily report Reviewed (does not publish).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/daily-reports/{reportId:guid}/publish",
                PublishDailyReport)
            .WithName("PublishDailyReport")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM publishes a Reviewed daily report to Owner.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/daily-reports/{reportId:guid}/return",
                ReturnDailyReport)
            .WithName("ReturnDailyReport")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM returns a submitted/under-review daily report to Supervisor (reason required).");

        app.MapPost(
                "/v1/supervisor/projects/{projectId:guid}/daily-reports/{reportId:guid}/open-correction",
                OpenDailyReportCorrection)
            .WithName("OpenDailyReportCorrection")
            .WithTags("ActiveProject-Supervisor")
            .WithSummary("Supervisor opens a new Draft correction after PM return (prior report retained).");

        app.MapGet(
                "/v1/owner/projects/{projectId:guid}/published-evidence",
                ListOwnerPublishedEvidence)
            .WithName("ListOwnerPublishedEvidence")
            .WithTags("ActiveProject-Owner")
            .WithSummary("Owner published evidence only — unpublished media never appears; no object keys.");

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
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor!, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IDailyReportWorkspace>();
        if (workspace is null)
            return Unavailable();

        var reports = await workspace.ListAsync(projectId, gate.Actor!, cancellationToken);
        return Results.Ok(ProjectReports(gate.Actor!, reports, ownerPolicy));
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
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor!, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IDailyReportWorkspace>();
        if (workspace is null)
            return Unavailable();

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
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor!, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IDailyReportWorkspace>();
        if (workspace is null)
            return Unavailable();

        var report = await workspace.GetByIdAsync(projectId, reportId, gate.Actor!, cancellationToken);
        if (report is null)
            return Results.NotFound();

        var projected = ProjectReports(gate.Actor!, [report], ownerPolicy);
        return projected.Count == 0 ? Results.NotFound() : Results.Ok(projected[0]);
    }

    private static async Task<IResult> CreateDailyReportDraft(
        Guid projectId,
        DailyReportDraftRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.SiteSupervisor)
            return Forbidden("Only the assigned Site Supervisor may create daily report drafts.");

        if (request is null)
            return BadRequest("Request body is required.");

        if (!Enum.TryParse<WeatherCondition>(request.WeatherCondition, ignoreCase: true, out var weather))
            return BadRequest($"Unknown weather condition '{request.WeatherCondition}'.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IDailyReportWorkspace>();
        if (workspace is null)
            return Unavailable();

        var existing = await workspace.GetByDateAsync(
            projectId, request.ReportDate, gate.Actor, cancellationToken);
        if (existing is not null)
        {
            return Results.Json(
                new
                {
                    title = "Conflict",
                    status = StatusCodes.Status409Conflict,
                    code = FieldOperationsErrorCode.InvalidReportState,
                    detail = $"A daily report already exists for {request.ReportDate:yyyy-MM-dd}."
                },
                statusCode: StatusCodes.Status409Conflict);
        }

        var created = DailySiteReportService.CreateDraft(
            gate.Actor,
            projectId,
            request.ReportDate,
            weather,
            DateTimeOffset.UtcNow);

        if (!created.IsSuccess)
            return FieldFailure(created.Error!);

        workspace.Save(created.Value!);
        return Results.Ok(ToDetail(created.Value!));
    }

    private static async Task<IResult> UpdateDailyReportDraft(
        Guid projectId,
        Guid reportId,
        DailyReportUpdateRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ResolveSupervisorReport(
            httpContext, actorFactory, services, projectId, reportId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (request is null)
            return BadRequest("Request body is required.");

        WeatherCondition? weather = null;
        if (!string.IsNullOrWhiteSpace(request.WeatherCondition))
        {
            if (!Enum.TryParse<WeatherCondition>(request.WeatherCondition, ignoreCase: true, out var parsed))
                return BadRequest($"Unknown weather condition '{request.WeatherCondition}'.");
            weather = parsed;
        }

        var updated = DailySiteReportService.UpdateDraft(
            ctx.Actor!,
            ctx.Report!,
            request.SummaryOfWork,
            request.LabourHeadcount,
            weather,
            request.MachineryOnSite,
            request.DeliveriesReceived,
            request.DelaysOrStoppages,
            request.SafetyIncidents);

        if (!updated.IsSuccess)
            return FieldFailure(updated.Error!);

        ctx.Workspace!.Save(updated.Value!);
        return Results.Ok(ToDetail(updated.Value!));
    }

    private static async Task<IResult> SubmitDailyReport(
        Guid projectId,
        Guid reportId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ResolveSupervisorReport(
            httpContext, actorFactory, services, projectId, reportId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        IReadOnlyList<AttendanceRecord>? attendanceForDay = null;
        var attendance = services.GetService<IAttendanceWorkspace>();
        if (attendance is not null)
        {
            attendanceForDay = await attendance.ListAttendanceAsync(
                projectId, ctx.Report!.ReportDate, ctx.Actor!, cancellationToken);
        }

        var requireMatch = attendanceForDay is { Count: > 0 };
        var submitted = DailySiteReportService.Submit(
            ctx.Actor!,
            ctx.Report!,
            DateTimeOffset.UtcNow,
            attendanceForDay,
            requireHeadcountMatch: requireMatch);

        if (!submitted.IsSuccess)
            return FieldFailure(submitted.Error!);

        ctx.Workspace!.Save(submitted.Value!);
        return Results.Ok(ToDetail(submitted.Value!));
    }

    private static async Task<IResult> BeginDailyReportReview(
        Guid projectId,
        Guid reportId,
        DailyReportVersionedRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ResolvePmReport(
            httpContext, actorFactory, services, projectId, reportId, request, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        var result = DailyReportReviewService.BeginReview(
            ctx.Actor!,
            ctx.Report!,
            request!.ExpectedRowVersion,
            DateTimeOffset.UtcNow);

        return PersistReview(ctx.Workspace!, result);
    }

    private static async Task<IResult> ApproveDailyReport(
        Guid projectId,
        Guid reportId,
        DailyReportVersionedRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ResolvePmReport(
            httpContext, actorFactory, services, projectId, reportId, request, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        var result = DailyReportReviewService.MarkReviewed(
            ctx.Actor!,
            ctx.Report!,
            request!.ExpectedRowVersion,
            DateTimeOffset.UtcNow);

        return PersistReview(ctx.Workspace!, result);
    }

    private static async Task<IResult> OpenDailyReportCorrection(
        Guid projectId,
        Guid reportId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ResolveSupervisorReport(
            httpContext, actorFactory, services, projectId, reportId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        var opened = DailyReportReviewService.OpenCorrectionDraft(
            ctx.Actor!,
            ctx.Report!,
            DateTimeOffset.UtcNow);

        if (!opened.IsSuccess)
            return FieldFailure(opened.Error!);

        ctx.Workspace!.Save(opened.Value!);
        var draft = opened.Value!;
        return Results.Ok(new DailyReportReviewReceiptDto(
            draft.Id,
            draft.ProjectId,
            draft.Status.ToString(),
            draft.RowVersion,
            draft.PublishedAt,
            "OpenCorrectionDraft"));
    }

    private static async Task<IResult> PublishDailyReport(
        Guid projectId,
        Guid reportId,
        DailyReportVersionedRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ResolvePmReport(
            httpContext, actorFactory, services, projectId, reportId, request, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        var result = DailyReportReviewService.Publish(
            ctx.Actor!,
            ctx.Report!,
            request!.ExpectedRowVersion,
            DateTimeOffset.UtcNow);

        return PersistReview(ctx.Workspace!, result);
    }

    private static async Task<IResult> ReturnDailyReport(
        Guid projectId,
        Guid reportId,
        DailyReportReturnRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return Results.Json(
                new
                {
                    title = "Bad Request",
                    status = StatusCodes.Status400BadRequest,
                    detail = "expectedRowVersion and returnReason are required."
                },
                statusCode: StatusCodes.Status400BadRequest);
        }

        var versioned = new DailyReportVersionedRequest(request.ExpectedRowVersion);
        var ctx = await ResolvePmReport(
            httpContext, actorFactory, services, projectId, reportId, versioned, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        var result = DailyReportReviewService.ReturnToSupervisor(
            ctx.Actor!,
            ctx.Report!,
            request.ReturnReason,
            request.ExpectedRowVersion,
            DateTimeOffset.UtcNow);

        return PersistReview(ctx.Workspace!, result);
    }

    private static async Task<IResult> ListOwnerPublishedEvidence(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        OwnerPublishedProjectionPolicy ownerPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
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
                    detail = "Only the project Owner may use Owner published evidence projections."
                },
                statusCode: StatusCodes.Status403Forbidden);
        }

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var evidenceClient = services.GetService<IOwnerPublishedEvidenceReadClient>();
        if (evidenceClient is null)
            return Unavailable();

        var sources = await evidenceClient.ListAsync(projectId, gate.Actor, cancellationToken);
        var projected = ownerPolicy.ProjectEvidenceList(gate.Actor, sources);
        return Results.Ok(projected);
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
            .Select(r => (object)new DailyReportDetailDto(
                r.Id,
                r.ProjectId,
                r.ReportDate,
                r.Status.ToString(),
                r.SummaryOfWork,
                r.LabourHeadcount,
                r.RowVersion,
                r.PublishedAt,
                r.ReturnReason))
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

    private static DailyReportDetailDto ToDetail(DailySiteReport report) =>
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

    private static async Task<(
        ActorContext? Actor,
        DailySiteReport? Report,
        IDailyReportWorkspace? Workspace,
        IResult? Error)> ResolveSupervisorReport(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        Guid projectId,
        Guid reportId,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return (null, null, null, gate.Error);

        if (gate.Actor!.Role != ActorRole.SiteSupervisor)
        {
            return (null, null, null, Forbidden(
                "Only the assigned Site Supervisor may edit or submit daily report drafts."));
        }

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return (null, null, null, Results.NotFound());

        var workspace = services.GetService<IDailyReportWorkspace>();
        if (workspace is null)
            return (null, null, null, Unavailable());

        var report = await workspace.GetByIdAsync(projectId, reportId, gate.Actor, cancellationToken);
        if (report is null)
            return (null, null, null, Results.NotFound());

        return (gate.Actor, report, workspace, null);
    }

    private static async Task<(
        ActorContext? Actor,
        DailySiteReport? Report,
        IDailyReportWorkspace? Workspace,
        IResult? Error)> ResolvePmReport(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        Guid projectId,
        Guid reportId,
        DailyReportVersionedRequest? request,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return (null, null, null, gate.Error);

        if (gate.Actor!.Role != ActorRole.ContractorPm)
        {
            return (null, null, null, Results.Json(
                new
                {
                    title = "Forbidden",
                    status = StatusCodes.Status403Forbidden,
                    detail = "Only the Contractor PM may approve/publish daily reports."
                },
                statusCode: StatusCodes.Status403Forbidden));
        }

        if (request is null)
        {
            return (null, null, null, Results.Json(
                new
                {
                    title = "Bad Request",
                    status = StatusCodes.Status400BadRequest,
                    detail = "expectedRowVersion is required."
                },
                statusCode: StatusCodes.Status400BadRequest));
        }

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return (null, null, null, Results.NotFound());

        var workspace = services.GetService<IDailyReportWorkspace>();
        if (workspace is null)
            return (null, null, null, Unavailable());

        var report = await workspace.GetByIdAsync(projectId, reportId, gate.Actor, cancellationToken);
        if (report is null)
            return (null, null, null, Results.NotFound());

        return (gate.Actor, report, workspace, null);
    }

    private static IResult PersistReview(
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

            return Results.Json(
                new
                {
                    title = "Daily report review rejected",
                    status,
                    code = result.Error.Code,
                    detail = result.Error.Message
                },
                statusCode: status);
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

    private static IResult FieldFailure(FieldOperationsError error)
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

        return Results.Json(
            new
            {
                title = "Daily report mutation rejected",
                status,
                code = error.Code,
                detail = error.Message
            },
            statusCode: status);
    }

    private static IResult Forbidden(string detail) =>
        Results.Json(
            new
            {
                title = "Forbidden",
                status = StatusCodes.Status403Forbidden,
                detail
            },
            statusCode: StatusCodes.Status403Forbidden);

    private static IResult BadRequest(string detail) =>
        Results.Json(
            new
            {
                title = "Bad Request",
                status = StatusCodes.Status400BadRequest,
                detail
            },
            statusCode: StatusCodes.Status400BadRequest);

    private static IResult Unavailable() =>
        Results.Json(
            new
            {
                title = "Service Unavailable",
                status = StatusCodes.Status503ServiceUnavailable,
                detail = "Enable BuildZync:EnableSyntheticFixtures in Development/Testing."
            },
            statusCode: StatusCodes.Status503ServiceUnavailable);
}
