using BuildZync.Api.Endpoints.Tender;
using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations;
using BuildZync.Infrastructure.Persistence;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Site Supervisor daily site report drafting, editing, submission, and correction endpoints.
/// </summary>
public static class SupervisorDailyReportEndpoints
{
    public static IEndpointRouteBuilder MapSupervisorDailyReportEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/supervisor/projects/{projectId:guid}/daily-reports/drafts",
                CreateDailyReportDraft)
            .WithName("CreateDailyReportDraft")
            .WithTags(ActiveProjectRoleTags.Supervisor)
            .WithSummary("Supervisor creates a daily report draft (does not submit).");

        app.MapPost(
                "/v1/supervisor/projects/{projectId}/daily-reports",
                CreateDailyReportDraftUnified)
            .Accepts<DailyReportDraftRequest>("application/json")
            .WithName("CreateDailyReport")
            .WithTags(ActiveProjectRoleTags.Supervisor)
            .WithSummary("Supervisor creates daily report draft (register synonym of /drafts; GUID or prj_ project id).");

        app.MapMethods(
                "/v1/supervisor/projects/{projectId:guid}/daily-reports/{reportId:guid}",
                ["PATCH"],
                UpdateDailyReportDraft)
            .WithName("UpdateDailyReportDraft")
            .WithTags(ActiveProjectRoleTags.Supervisor)
            .WithSummary("Supervisor updates a Draft daily report before submit.");

        app.MapPost(
                "/v1/supervisor/projects/{projectId:guid}/daily-reports/{reportId:guid}/submit",
                SubmitDailyReport)
            .WithName("SubmitDailyReport")
            .WithTags(ActiveProjectRoleTags.Supervisor)
            .WithSummary("Supervisor submits a Draft daily report for PM review.");

        app.MapPost(
                "/v1/supervisor/projects/{projectId:guid}/daily-reports/{reportId:guid}/open-correction",
                OpenDailyReportCorrection)
            .WithName("OpenDailyReportCorrection")
            .WithTags(ActiveProjectRoleTags.Supervisor)
            .WithSummary("Supervisor opens a new Draft correction after PM return (prior report retained).");

        return app;
    }

    private static Task<IResult> CreateDailyReportDraftUnified(
        string projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(projectId, out var projectGuid))
        {
            var db = services.GetRequiredService<BuildZyncDbContext>();
            return SupervisorOperationsEndpoints.SubmitDailySiteReport(projectId, httpContext, db, cancellationToken);
        }

        return CreateDailyReportDraftCoreAsync(
            projectGuid,
            () => ActiveProjectHttpHelpers.ReadJsonAsync<DailyReportDraftRequest>(httpContext.Request, cancellationToken),
            httpContext,
            actorFactory,
            services,
            cancellationToken);
    }

    private static Task<IResult> CreateDailyReportDraft(
        Guid projectId,
        DailyReportDraftRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken) =>
        CreateDailyReportDraftCoreAsync(
            projectId,
            () => Task.FromResult<(DailyReportDraftRequest? Value, IResult? Error)>((request, null)),
            httpContext,
            actorFactory,
            services,
            cancellationToken);

    private static async Task<IResult> CreateDailyReportDraftCoreAsync(
        Guid projectId,
        Func<Task<(DailyReportDraftRequest? Value, IResult? Error)>> readRequestAsync,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.SiteSupervisor)
            return ActiveProjectHttpHelpers.Forbidden("Only the assigned Site Supervisor may create daily report drafts.");

        var (request, readError) = await readRequestAsync();
        if (readError is not null)
            return readError;

        if (request is null)
            return ActiveProjectHttpHelpers.BadRequest("Request body is required.");

        if (!Enum.TryParse<WeatherCondition>(request.WeatherCondition, ignoreCase: true, out var weather))
            return ActiveProjectHttpHelpers.BadRequest($"Unknown weather condition '{request.WeatherCondition}'.");

        var workspace = services.GetService<IDailyReportWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var existing = await workspace.GetByDateAsync(
            projectId, request.ReportDate, gate.Actor, cancellationToken);
        if (existing is not null)
        {
            return ActiveProjectHttpHelpers.DomainError(
                "Conflict",
                StatusCodes.Status409Conflict,
                FieldOperationsErrorCode.InvalidReportState.ToString(),
                $"A daily report already exists for {request.ReportDate:yyyy-MM-dd}.");
        }

        var created = DailySiteReportService.CreateDraft(
            gate.Actor,
            projectId,
            request.ReportDate,
            weather,
            DateTimeOffset.UtcNow);

        if (!created.IsSuccess)
            return ActiveProjectDailyReportSharedEndpoints.FieldFailure(created.Error!);

        workspace.Save(created.Value!);
        return Results.Ok(ActiveProjectDailyReportSharedEndpoints.ToDetail(created.Value!));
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
        var ctx = await ActiveProjectDailyReportSharedEndpoints.ResolveSupervisorReportAsync(
            httpContext, actorFactory, services, projectId, reportId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (request is null)
            return ActiveProjectHttpHelpers.BadRequest("Request body is required.");

        WeatherCondition? weather = null;
        if (!string.IsNullOrWhiteSpace(request.WeatherCondition))
        {
            if (!Enum.TryParse<WeatherCondition>(request.WeatherCondition, ignoreCase: true, out var parsed))
                return ActiveProjectHttpHelpers.BadRequest($"Unknown weather condition '{request.WeatherCondition}'.");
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
            return ActiveProjectDailyReportSharedEndpoints.FieldFailure(updated.Error!);

        ctx.Workspace!.Save(updated.Value!);
        return Results.Ok(ActiveProjectDailyReportSharedEndpoints.ToDetail(updated.Value!));
    }

    private static async Task<IResult> SubmitDailyReport(
        Guid projectId,
        Guid reportId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ActiveProjectDailyReportSharedEndpoints.ResolveSupervisorReportAsync(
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
            return ActiveProjectDailyReportSharedEndpoints.FieldFailure(submitted.Error!);

        ctx.Workspace!.Save(submitted.Value!);
        return Results.Ok(ActiveProjectDailyReportSharedEndpoints.ToDetail(submitted.Value!));
    }

    private static async Task<IResult> OpenDailyReportCorrection(
        Guid projectId,
        Guid reportId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ActiveProjectDailyReportSharedEndpoints.ResolveSupervisorReportAsync(
            httpContext, actorFactory, services, projectId, reportId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        var opened = DailyReportReviewService.OpenCorrectionDraft(
            ctx.Actor!,
            ctx.Report!,
            DateTimeOffset.UtcNow);

        if (!opened.IsSuccess)
            return ActiveProjectDailyReportSharedEndpoints.FieldFailure(opened.Error!);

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
}
