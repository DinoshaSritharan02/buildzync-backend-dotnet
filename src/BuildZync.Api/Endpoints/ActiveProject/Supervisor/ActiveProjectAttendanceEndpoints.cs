using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Batch-6 attendance muster HTTP: Supervisor attest + role-scoped muster reads.
/// Workforce members are records only (no BuildZync login / self-service).
/// </summary>
public static class ActiveProjectAttendanceEndpoints
{
    public static IEndpointRouteBuilder MapActiveProjectAttendanceEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/supervisor/projects/{projectId:guid}/attendance/muster",
                RecordMuster)
            .WithName("RecordAttendanceMuster")
            .WithTags("ActiveProject-Supervisor")
            .WithSummary("Supervisor attests one workforce member on the daily muster roll.");

        app.MapGet(
                "/v1/supervisor/projects/{projectId:guid}/attendance/today",
                ListSupervisorAttendanceToday)
            .WithName("ListSupervisorAttendanceToday")
            .WithTags("ActiveProject-Supervisor")
            .WithSummary("Supervisor views today's attendance attestations for the assigned project.");

        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/attendance/muster",
                ListContractorMuster)
            .WithName("ListContractorAttendanceMuster")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("Contractor PM reviews muster roll call for a project date.");

        app.MapPost(
                "/v1/supervisor/projects/{projectId:guid}/attendance/check-in",
                CheckIn)
            .WithName("AttendanceCheckIn")
            .WithTags("ActiveProject-Supervisor")
            .WithSummary("Supervisor morning check-in (Day shift present) for one workforce member.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/attendance/muster/verify",
                VerifyMuster)
            .WithName("VerifyAttendanceMuster")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM verifies present headcount for a muster date (no photo purge invent).");

        return app;
    }

    private static async Task<IResult> CheckIn(
        Guid projectId,
        AttendanceCheckInRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return BadRequest("Request body is required.");

        return await RecordMuster(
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

    private static async Task<IResult> RecordMuster(
        Guid projectId,
        AttendanceMusterRequest? request,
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
            return Forbidden("Only the assigned Site Supervisor may attest muster attendance.");

        if (request is null)
            return BadRequest("Request body is required.");

        if (!Enum.TryParse<ShiftType>(request.ShiftType, ignoreCase: true, out var shift))
            return BadRequest($"Unknown shift type '{request.ShiftType}'.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IAttendanceWorkspace>();
        if (workspace is null)
            return Unavailable();

        var member = await workspace.GetWorkforceMemberAsync(request.WorkforceMemberId, cancellationToken);
        if (member is null)
            return Results.NotFound();

        if (gate.Actor.OrganisationId is Guid orgId && member.OrganisationId != orgId)
        {
            return Forbidden("Workforce member is outside the Supervisor organisation.");
        }

        var existing = await workspace.ListAttendanceAsync(
            projectId, request.Date, gate.Actor, cancellationToken);

        var recorded = AttendanceService.Record(
            gate.Actor,
            projectId,
            member,
            request.Date,
            shift,
            request.IsPresent,
            request.HoursWorked,
            DateTimeOffset.UtcNow,
            existing);

        if (!recorded.IsSuccess)
            return FieldFailure(recorded.Error!);

        workspace.SaveAttendance(recorded.Value!);
        return Results.Ok(await ToDto(workspace, recorded.Value!, cancellationToken));
    }

    private static async Task<IResult> ListSupervisorAttendanceToday(
        Guid projectId,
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
            return Forbidden("Only the assigned Site Supervisor may list today's attendance.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IAttendanceWorkspace>();
        if (workspace is null)
            return Unavailable();

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var rows = await workspace.ListAttendanceAsync(projectId, today, gate.Actor, cancellationToken);
        var dtos = new List<AttendanceRecordDto>(rows.Count);
        foreach (var row in rows)
            dtos.Add(await ToDto(workspace, row, cancellationToken));

        return Results.Ok(dtos);
    }

    private static async Task<IResult> ListContractorMuster(
        Guid projectId,
        DateOnly? date,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may review project muster rolls.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IAttendanceWorkspace>();
        if (workspace is null)
            return Unavailable();

        var musterDate = date ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var rows = await workspace.ListAttendanceAsync(projectId, musterDate, gate.Actor, cancellationToken);
        var dtos = new List<AttendanceRecordDto>(rows.Count);
        foreach (var row in rows)
            dtos.Add(await ToDto(workspace, row, cancellationToken));

        return Results.Ok(dtos);
    }

    private static async Task<IResult> VerifyMuster(
        Guid projectId,
        AttendanceMusterVerifyRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may verify muster present counts.");

        if (request is null)
            return BadRequest("date is required.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IAttendanceWorkspace>();
        if (workspace is null)
            return Unavailable();

        var rows = await workspace.ListAttendanceAsync(
            projectId, request.Date, gate.Actor, cancellationToken);
        var present = AttendanceService.CountPresent(projectId, request.Date, rows);

        return Results.Ok(new AttendanceMusterVerifyReceiptDto(
            projectId,
            request.Date,
            present,
            rows.Count));
    }

    private static async Task<AttendanceRecordDto> ToDto(
        IAttendanceWorkspace workspace,
        AttendanceRecord record,
        CancellationToken cancellationToken)
    {
        var member = await workspace.GetWorkforceMemberAsync(record.WorkforceMemberId, cancellationToken);
        return new AttendanceRecordDto(
            record.Id,
            record.ProjectId,
            record.WorkforceMemberId,
            member?.FullName ?? string.Empty,
            member?.TradeType ?? string.Empty,
            record.Date,
            record.ShiftType.ToString(),
            record.IsPresent,
            record.HoursWorked,
            record.SupervisorUserId,
            record.CreatedAt);
    }

    private static IResult FieldFailure(FieldOperationsError error)
    {
        var status = error.Code switch
        {
            FieldOperationsErrorCode.ActorNotInScope => StatusCodes.Status403Forbidden,
            FieldOperationsErrorCode.DuplicateAttendance => StatusCodes.Status409Conflict,
            FieldOperationsErrorCode.WorkerSelfServiceDenied => StatusCodes.Status403Forbidden,
            _ => StatusCodes.Status400BadRequest
        };

        return Results.Json(
            new
            {
                title = "Attendance mutation rejected",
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
