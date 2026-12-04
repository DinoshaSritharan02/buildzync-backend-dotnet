using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.PlanningQuality;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.PlanningQuality.Execution;
using BuildZync.Domain.Modules.PlanningQuality.Forecasting;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Batch-13 forecast snapshot HTTP (M4-08). Captures baseline/revision; does not invoke AI.
/// </summary>
public static class ActiveProjectForecastEndpoints
{
    public static IEndpointRouteBuilder MapActiveProjectForecastEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/forecast-snapshots",
                ListSnapshots)
            .WithName("ListForecastSnapshots")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("List forecast-ready snapshots (no AI prediction payloads).");

        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/forecast-snapshots/{snapshotId:guid}",
                GetSnapshot)
            .WithName("GetForecastSnapshot")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("Get one forecast snapshot summary (no AI prediction payloads).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/forecast-snapshots/baseline",
                CreateBaseline)
            .WithName("CreateForecastBaseline")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("Create a locked forecast baseline from current planning tasks.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/forecast-snapshots/revisions",
                CreateRevision)
            .WithName("CreateForecastRevision")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("Create a forecast revision against a baseline (exact next revision number).");

        return app;
    }

    private static async Task<IResult> ListSnapshots(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolvePm(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        var snapshots = await gate.Workspace!.ListAsync(projectId, cancellationToken);
        return Results.Ok(snapshots.Select(ToDto).ToList());
    }

    private static async Task<IResult> GetSnapshot(
        Guid projectId,
        Guid snapshotId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolvePm(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        var snapshot = await gate.Workspace!.GetAsync(snapshotId, cancellationToken);
        if (snapshot is null || snapshot.ProjectId != projectId)
            return Results.NotFound();

        return Results.Ok(ToDto(snapshot));
    }

    private static async Task<IResult> CreateBaseline(
        Guid projectId,
        ForecastBaselineCreateRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolvePm(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.OrganisationId is not Guid orgId)
            return Forbidden("PM organisation scope is required.");

        var inputs = await BuildInputs(projectId, gate.Snapshot!, services, gate.Actor, cancellationToken);
        if (inputs.Error is not null)
            return inputs.Error;

        var created = TaskForecastSnapshotService.CreateBaseline(
            orgId,
            projectId,
            gate.Actor.UserId,
            DateTimeOffset.UtcNow,
            inputs.Tasks!,
            request?.Notes ?? "baseline");

        if (!created.IsSuccess)
            return ForecastFailure(created.Error!);

        gate.Workspace!.Save(created.Value!);
        return Results.Ok(ToDto(created.Value!));
    }

    private static async Task<IResult> CreateRevision(
        Guid projectId,
        ForecastRevisionCreateRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolvePm(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (request is null || request.BaselineSnapshotId == Guid.Empty)
            return BadRequest("baselineSnapshotId and expectedNextRevisionNumber are required.");

        var baseline = await gate.Workspace!.GetAsync(request.BaselineSnapshotId, cancellationToken);
        if (baseline is null || baseline.ProjectId != projectId)
            return Results.NotFound();

        var inputs = await BuildInputs(projectId, gate.Snapshot!, services, gate.Actor!, cancellationToken);
        if (inputs.Error is not null)
            return inputs.Error;

        var created = TaskForecastSnapshotService.CreateRevision(
            baseline,
            gate.Actor!.UserId,
            DateTimeOffset.UtcNow,
            inputs.Tasks!,
            request.ExpectedNextRevisionNumber,
            request.Notes);

        if (!created.IsSuccess)
            return ForecastFailure(created.Error!);

        gate.Workspace.Save(created.Value!);
        return Results.Ok(ToDto(created.Value!));
    }

    private static async Task<(
        ActorContext? Actor,
        IForecastWorkspace? Workspace,
        BuildZync.Contracts.Modules.ActiveProject.ActiveProjectSnapshotDto? Snapshot,
        IResult? Error)> ResolvePm(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        Guid projectId,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return (null, null, null, gate.Error);

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return (null, null, null, Forbidden("Only the Contractor PM may manage forecast snapshots."));

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return (null, null, null, Results.NotFound());

        var workspace = services.GetService<IForecastWorkspace>();
        if (workspace is null)
            return (null, null, null, Unavailable());

        return (gate.Actor, workspace, snapshot, null);
    }

    private static async Task<(IReadOnlyList<TaskForecastInput>? Tasks, IResult? Error)> BuildInputs(
        Guid projectId,
        BuildZync.Contracts.Modules.ActiveProject.ActiveProjectSnapshotDto snapshot,
        IServiceProvider services,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        var planning = services.GetService<ITaskPlanningReadClient>();
        var execution = services.GetService<ITaskExecutionWorkspace>();
        if (planning is null)
            return (null, Unavailable());

        var milestoneIds = snapshot.Milestones.Count > 0
            ? snapshot.Milestones.Select(m => m.MilestoneId).Distinct().ToArray()
            : new[]
            {
                SyntheticFixtureIds.FoundationMilestoneId,
                SyntheticFixtureIds.SuperstructureMilestoneId
            };

        var all = new List<TaskPlanningSource>();
        foreach (var milestoneId in milestoneIds)
        {
            var chunk = await planning.ListTasksAsync(projectId, milestoneId, actor, cancellationToken);
            all.AddRange(chunk);
        }

        if (all.Count == 0)
            return (null, BadRequest("No planning tasks available to snapshot."));

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var inputs = new List<TaskForecastInput>();

        foreach (var source in all)
        {
            var exec = execution is null
                ? null
                : await execution.GetAsync(projectId, source.TaskId, cancellationToken);

            var status = exec?.Status
                ?? (Enum.TryParse<ProjectTaskStatus>(source.Status, true, out var parsed)
                    ? parsed
                    : ProjectTaskStatus.NotStarted);

            inputs.Add(new TaskForecastInput(
                source.TaskId,
                source.ProjectId,
                source.MilestoneId,
                status,
                exec?.CompletionPct ?? source.CompletionPct,
                PlannedStartDate: today.AddDays(-7),
                PlannedEndDate: today.AddDays(14),
                BaselineCompletionDate: today.AddDays(21),
                SourceRowVersion: exec?.RowVersion ?? 1));
        }

        return (inputs, null);
    }

    private static ForecastSnapshotDto ToDto(TaskForecastSnapshot s) =>
        new(
            s.SnapshotId,
            s.OrganisationId,
            s.ProjectId,
            s.Revision.RevisionNumber,
            s.Revision.IsBaseline,
            s.Revision.BaselineSnapshotId,
            s.Revision.ContentHash,
            s.Revision.Notes,
            s.Revision.CapturedAt,
            s.Tasks.Count);

    private static IResult ForecastFailure(ForecastSnapshotError error)
    {
        var status = error.Code switch
        {
            ForecastSnapshotErrorCode.BaselineNotFound => StatusCodes.Status404NotFound,
            ForecastSnapshotErrorCode.RevisionGap => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };

        return Results.Json(
            new
            {
                title = "Forecast snapshot rejected",
                status,
                code = error.Code,
                detail = error.Message
            },
            statusCode: status);
    }

    private static IResult Forbidden(string detail) =>
        Results.Json(
            new { title = "Forbidden", status = StatusCodes.Status403Forbidden, detail },
            statusCode: StatusCodes.Status403Forbidden);

    private static IResult BadRequest(string detail) =>
        Results.Json(
            new { title = "Bad Request", status = StatusCodes.Status400BadRequest, detail },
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
