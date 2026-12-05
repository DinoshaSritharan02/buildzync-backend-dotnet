using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Contractor PM Active Project attendance muster review and headcount verification endpoints.
/// </summary>
public static class ContractorAttendanceEndpoints
{
    public static IEndpointRouteBuilder MapContractorAttendanceEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/attendance/muster",
                ListContractorMuster)
            .WithName("ListContractorAttendanceMuster")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("Contractor PM reviews muster roll call for a project date.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/attendance/muster/verify",
                VerifyMuster)
            .WithName("VerifyAttendanceMuster")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM verifies present headcount for a muster date (no photo purge invent).");

        return app;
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
            httpContext, actorFactory, services, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may review project muster rolls.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IAttendanceWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var musterDate = date ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var rows = await workspace.ListAttendanceAsync(projectId, musterDate, gate.Actor, cancellationToken);
        var dtos = new List<AttendanceRecordDto>(rows.Count);
        foreach (var row in rows)
            dtos.Add(await ActiveProjectAttendanceHelpers.ToDtoAsync(workspace, row, cancellationToken));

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
            httpContext, actorFactory, services, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may verify muster present counts.");

        if (request is null)
            return ActiveProjectHttpHelpers.BadRequest("date is required.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IAttendanceWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var rows = await workspace.ListAttendanceAsync(
            projectId, request.Date, gate.Actor, cancellationToken);
        var present = AttendanceService.CountPresent(projectId, request.Date, rows);

        return Results.Ok(new AttendanceMusterVerifyReceiptDto(
            projectId,
            request.Date,
            present,
            rows.Count));
    }
}
