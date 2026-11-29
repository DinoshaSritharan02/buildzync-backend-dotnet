using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Shared muster recording, DTO mapping, and error formatting for Supervisor and Contractor attendance endpoints.
/// </summary>
internal static class ActiveProjectAttendanceHelpers
{
    public static async Task<IResult> RecordMusterAsync(
        Guid projectId,
        AttendanceMusterRequest? request,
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
            return ActiveProjectHttpHelpers.Forbidden("Only the assigned Site Supervisor may attest muster attendance.");

        if (request is null)
            return ActiveProjectHttpHelpers.BadRequest("Request body is required.");

        if (!Enum.TryParse<ShiftType>(request.ShiftType, ignoreCase: true, out var shift))
            return ActiveProjectHttpHelpers.BadRequest($"Unknown shift type '{request.ShiftType}'.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IAttendanceWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var member = await workspace.GetWorkforceMemberAsync(request.WorkforceMemberId, cancellationToken);
        if (member is null)
            return Results.NotFound();

        if (gate.Actor.OrganisationId is Guid orgId && member.OrganisationId != orgId)
        {
            return ActiveProjectHttpHelpers.Forbidden("Workforce member is outside the Supervisor organisation.");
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
        return Results.Ok(await ToDtoAsync(workspace, recorded.Value!, cancellationToken));
    }

    public static async Task<AttendanceRecordDto> ToDtoAsync(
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

        return ActiveProjectHttpHelpers.DomainError(
            "Attendance mutation rejected",
            status,
            error.Code.ToString(),
            error.Message);
    }
}
