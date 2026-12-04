using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Domain.Modules.FieldOperations;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Contractor PM daily report review, approval, publication to Owner, and return endpoints.
/// (Reviewed ≠ Published).
/// </summary>
public static class ContractorDailyReportEndpoints
{
    public static IEndpointRouteBuilder MapContractorDailyReportEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/daily-reports/{reportId:guid}/begin-review",
                BeginDailyReportReview)
            .WithName("BeginDailyReportReview")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM begins review of a Submitted daily report (moves to UnderReview).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/daily-reports/{reportId:guid}/approve",
                ApproveDailyReport)
            .WithName("ApproveDailyReport")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM marks daily report Reviewed (does not publish).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/daily-reports/{reportId:guid}/publish",
                PublishDailyReport)
            .WithName("PublishDailyReport")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM publishes a Reviewed daily report to Owner.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/daily-reports/{reportId:guid}/return",
                ReturnDailyReport)
            .WithName("ReturnDailyReport")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM returns a submitted/under-review daily report to Supervisor (reason required).");

        return app;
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
        var ctx = await ActiveProjectDailyReportSharedEndpoints.ResolvePmReportAsync(
            httpContext, actorFactory, services, projectId, reportId, request, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        var result = DailyReportReviewService.BeginReview(
            ctx.Actor!,
            ctx.Report!,
            request!.ExpectedRowVersion,
            DateTimeOffset.UtcNow);

        return ActiveProjectDailyReportSharedEndpoints.PersistReview(ctx.Workspace!, result);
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
        var ctx = await ActiveProjectDailyReportSharedEndpoints.ResolvePmReportAsync(
            httpContext, actorFactory, services, projectId, reportId, request, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        var result = DailyReportReviewService.MarkReviewed(
            ctx.Actor!,
            ctx.Report!,
            request!.ExpectedRowVersion,
            DateTimeOffset.UtcNow);

        return ActiveProjectDailyReportSharedEndpoints.PersistReview(ctx.Workspace!, result);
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
        var ctx = await ActiveProjectDailyReportSharedEndpoints.ResolvePmReportAsync(
            httpContext, actorFactory, services, projectId, reportId, request, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        var result = DailyReportReviewService.Publish(
            ctx.Actor!,
            ctx.Report!,
            request!.ExpectedRowVersion,
            DateTimeOffset.UtcNow);

        return ActiveProjectDailyReportSharedEndpoints.PersistReview(ctx.Workspace!, result);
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
            return ActiveProjectHttpHelpers.BadRequest("expectedRowVersion and returnReason are required.");

        var versioned = new DailyReportVersionedRequest(request.ExpectedRowVersion);
        var ctx = await ActiveProjectDailyReportSharedEndpoints.ResolvePmReportAsync(
            httpContext, actorFactory, services, projectId, reportId, versioned, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        var result = DailyReportReviewService.ReturnToSupervisor(
            ctx.Actor!,
            ctx.Report!,
            request.ReturnReason,
            request.ExpectedRowVersion,
            DateTimeOffset.UtcNow);

        return ActiveProjectDailyReportSharedEndpoints.PersistReview(ctx.Workspace!, result);
    }
}
