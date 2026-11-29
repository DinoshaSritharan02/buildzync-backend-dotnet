using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Domain.Common;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Site Supervisor Active Project attendance check-in, muster recording, and daily roll endpoints.
/// </summary>
public static class SupervisorAttendanceEndpoints
{
    public static IEndpointRouteBuilder MapSupervisorAttendanceEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/supervisor/projects/{projectId:guid}/attendance/muster",
                RecordMuster)
            .WithName("RecordAttendanceMuster")
            .WithTags(ActiveProjectRoleTags.Supervisor)
            .WithSummary("Supervisor attests one workforce member on the daily muster roll.");

        app.MapGet(
                "/v1/supervisor/projects/{projectId:guid}/attendance/today",
                ListSupervisorAttendanceToday)
            .WithName("ListSupervisorAttendanceToday")
            .WithTags(ActiveProjectRoleTags.Supervisor)
            .WithSummary("Supervisor views today's attendance attestations for the assigned project.");

        app.MapPost(
                "/v1/supervisor/projects/{projectId:guid}/attendance/check-in",
                CheckIn)
            .WithName("AttendanceCheckIn")
            .WithTags(ActiveProjectRoleTags.Supervisor)
            .WithSummary("Supervisor morning check-in (Day shift present) for one workforce member.");

        return app;
    }

    private static Task<IResult> RecordMuster(
        Guid projectId,
        AttendanceMusterRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken) =>
        ActiveProjectAttendanceHelpers.RecordMusterAsync(
            projectId, request, httpContext, actorFactory, services, cancellationToken);

    private static Task<IResult> CheckIn(
        Guid projectId,
        AttendanceCheckInRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Task.FromResult(ActiveProjectHttpHelpers.BadRequest("Request body is required."));

        return ActiveProjectAttendanceHelpers.RecordMusterAsync(
            projectId,
            new AttendanceMusterRequest(
                request.WorkforceMemberId,
                request.Date,
                "Day",
                IsPresent: true,
                request.HoursWorked),
            httpContext,
            actorFactory,
            services,
            cancellationToken);
    }

    private static async Task<IResult> ListSupervisorAttendanceToday(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.SiteSupervisor)
            return ActiveProjectHttpHelpers.Forbidden("Only the assigned Site Supervisor may list today's attendance.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IAttendanceWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var rows = await workspace.ListAttendanceAsync(projectId, today, gate.Actor, cancellationToken);
        var dtos = new List<AttendanceRecordDto>(rows.Count);
        foreach (var row in rows)
            dtos.Add(await ActiveProjectAttendanceHelpers.ToDtoAsync(workspace, row, cancellationToken));

        return Results.Ok(dtos);
    }
}
