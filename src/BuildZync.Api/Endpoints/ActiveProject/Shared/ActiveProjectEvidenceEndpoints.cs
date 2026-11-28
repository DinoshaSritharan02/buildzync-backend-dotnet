using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations.Media;
using BuildZync.Domain.Modules.PlanningQuality.Execution;
using BuildZync.Domain.Modules.PlanningQuality.Quality;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Batch-10 evidence + task complete HTTP: upload intent → complete → submit evidence.
/// Upload retries never create task evidence (no false submit).
/// </summary>
public static class ActiveProjectEvidenceEndpoints
{
    public static IEndpointRouteBuilder MapActiveProjectEvidenceEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost("/v1/files/upload-sessions", CreateUploadSession)
            .WithName("CreateEvidenceUploadSession")
            .WithTags("ActiveProject-Shared")
            .WithSummary("Create a private evidence upload intent (Supervisor/PM).");

        app.MapPost("/v1/files/{assetId:guid}/complete", CompleteUpload)
            .WithName("CompleteEvidenceUpload")
            .WithTags("ActiveProject-Shared")
            .WithSummary("Complete a Pending upload intent; assetId is placeholder until complete returns the real id.");

        app.MapPost("/v1/files/upload-sessions/{intentId:guid}/retry", RetryUploadSession)
            .WithName("RetryEvidenceUploadSession")
            .WithTags("ActiveProject-Shared")
            .WithSummary("Retry a Pending/Failed upload intent (never creates task evidence).");

        app.MapPost(
                "/v1/supervisor/projects/{projectId:guid}/tasks/{taskId:guid}/complete",
                CompleteTask)
            .WithName("CompleteSupervisorTask")
            .WithTags("ActiveProject-Supervisor")
            .WithSummary("Supervisor submits task evidence and moves task to ReadyForInspection.");

        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/milestones/{milestoneId:guid}/accept",
                AcceptMilestone)
            .WithName("AcceptMilestone")
            .WithTags("ActiveProject-Owner")
            .WithSummary("Owner accepts a milestone UnderReview (exact row version).");

        app.MapPost("/v1/files/{assetId:guid}/download-grants", CreateDownloadGrant)
            .WithName("CreateEvidenceDownloadGrant")
            .WithTags("ActiveProject-Shared")
            .WithSummary("Issue a short-lived authorised download grant (no public URLs / object keys).");

        return app;
    }

    private static async Task<IResult> CreateUploadSession(
        MediaUploadSessionRequest? request,
        Guid? projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var actorGate = await SyntheticActorEndpointGate.ResolveActorAsync(httpContext, actorFactory);
        if (actorGate.Error is not null)
            return actorGate.Error;

        if (request is null)
            return BadRequest("Request body is required.");

        Guid resolvedProjectId = projectId ?? Guid.Empty;
        if (resolvedProjectId == Guid.Empty &&
            Guid.TryParse(httpContext.Request.Query["projectId"], out var fromQuery))
        {
            resolvedProjectId = fromQuery;
        }

        if (resolvedProjectId == Guid.Empty &&
            actorGate.Actor!.AssignedProjectIds.Count > 0)
        {
            resolvedProjectId = actorGate.Actor.AssignedProjectIds[0];
        }

        if (resolvedProjectId == Guid.Empty)
            return BadRequest("projectId query is required.");

        var client = services.GetService<IActiveProjectReadClient>();
        if (client is null)
            return Unavailable();

        var snapshot = await client.GetSnapshotAsync(resolvedProjectId, actorGate.Actor!, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IEvidenceMediaWorkspace>();
        if (workspace is null)
            return Unavailable();

        var created = EvidenceMediaService.CreateUploadIntent(
            actorGate.Actor!,
            resolvedProjectId,
            request.TaskId,
            request.MimeType,
            request.SizeBytes,
            DateTimeOffset.UtcNow);

        if (!created.IsSuccess)
            return MediaFailure(created.Error!);

        workspace.SaveIntent(created.Value!);
        return Results.Ok(ToIntentDto(created.Value!));
    }

    private static async Task<IResult> RetryUploadSession(
        Guid intentId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var actorGate = await SyntheticActorEndpointGate.ResolveActorAsync(httpContext, actorFactory);
        if (actorGate.Error is not null)
            return actorGate.Error;

        var workspace = services.GetService<IEvidenceMediaWorkspace>();
        if (workspace is null)
            return Unavailable();

        var intent = await workspace.GetIntentAsync(intentId, cancellationToken);
        if (intent is null)
            return Results.NotFound();

        if (intent.UploadedByUserId != actorGate.Actor!.UserId &&
            actorGate.Actor.Role != ActorRole.ContractorPm)
        {
            return Forbidden("Only the intent owner (or PM) may retry this upload.");
        }

        var retried = EvidenceMediaService.RetryUploadIntent(intent);
        if (!retried.IsSuccess)
            return MediaFailure(retried.Error!);

        workspace.SaveIntent(retried.Value!);
        return Results.Ok(ToIntentDto(retried.Value!));
    }

    private static async Task<IResult> CompleteUpload(
        Guid assetId,
        MediaCompleteUploadRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        _ = assetId; // register path uses assetId; intent is authoritative until complete minting
        var actorGate = await SyntheticActorEndpointGate.ResolveActorAsync(httpContext, actorFactory);
        if (actorGate.Error is not null)
            return actorGate.Error;

        if (request is null)
            return BadRequest("Request body is required.");

        if (!Enum.TryParse<FileAccessClass>(request.AccessClass, ignoreCase: true, out var accessClass))
            return BadRequest($"Unknown access class '{request.AccessClass}'.");

        var workspace = services.GetService<IEvidenceMediaWorkspace>();
        if (workspace is null)
            return Unavailable();

        var intent = await workspace.GetIntentAsync(request.IntentId, cancellationToken);
        if (intent is null)
            return Results.NotFound();

        if (intent.UploadedByUserId != actorGate.Actor!.UserId &&
            actorGate.Actor.Role != ActorRole.ContractorPm)
        {
            return Forbidden("Only the intent owner (or PM) may complete this upload.");
        }

        var completed = EvidenceMediaService.CompleteUpload(
            intent,
            request.ObjectKey,
            request.Sha256,
            accessClass,
            actorGate.Actor.OrganisationId,
            DateTimeOffset.UtcNow,
            fileAssetId: assetId == Guid.Empty ? null : assetId);

        if (!completed.IsSuccess)
            return MediaFailure(completed.Error!);

        var (nextIntent, asset) = completed.Value!;
        workspace.SaveIntent(nextIntent);
        workspace.SaveAsset(asset);

        return Results.Ok(new MediaAssetDto(
            asset.Id,
            nextIntent.Id,
            asset.ProjectId ?? nextIntent.ProjectId,
            asset.AccessClass.ToString(),
            asset.MimeType,
            asset.SizeBytes,
            asset.StorageState.ToString()));
    }

    private static async Task<IResult> CompleteTask(
        Guid projectId,
        Guid taskId,
        TaskCompleteRequest? request,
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
            return Forbidden("Only the assigned Site Supervisor may complete/submit tasks.");

        if (request is null)
            return BadRequest("Request body is required.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var evidenceWs = services.GetService<IEvidenceMediaWorkspace>();
        var taskWs = services.GetService<ITaskExecutionWorkspace>();
        if (evidenceWs is null || taskWs is null)
            return Unavailable();

        var task = await taskWs.GetAsync(projectId, taskId, cancellationToken);
        if (task is null)
            return Results.NotFound();

        var intent = await evidenceWs.GetIntentAsync(request.UploadIntentId, cancellationToken);
        var asset = await evidenceWs.GetAssetAsync(request.FileAssetId, cancellationToken);
        if (intent is null || asset is null)
            return Results.NotFound();

        var existingForIntent = await evidenceWs.ListEvidenceForIntentAsync(
            request.UploadIntentId, cancellationToken);

        var evidence = EvidenceMediaService.SubmitTaskEvidence(
            gate.Actor,
            intent,
            asset,
            taskId,
            request.EvidenceVersion ?? 1,
            DateTimeOffset.UtcNow,
            existingForIntent);

        if (!evidence.IsSuccess)
            return MediaFailure(evidence.Error!);

        var transition = TaskLifecycleService.Transition(
            task,
            ProjectTaskStatus.ReadyForInspection,
            gate.Actor.UserId,
            request.ExpectedRowVersion,
            DateTimeOffset.UtcNow,
            reason: null,
            completionPct: 100);

        if (!transition.IsSuccess)
            return ExecFailure(transition.Error!);

        evidenceWs.SaveEvidence(evidence.Value!);
        taskWs.Save(transition.Value!.State);

        return Results.Ok(new TaskExecutionReceiptDto(
            transition.Value.State.TaskId,
            transition.Value.State.ProjectId,
            transition.Value.State.MilestoneId,
            transition.Value.State.Status.ToString(),
            transition.Value.State.CompletionPct,
            transition.Value.State.RowVersion,
            evidence.Value!.Id,
            evidence.Value.ReviewState.ToString()));
    }

    private static async Task<IResult> AcceptMilestone(
        Guid projectId,
        Guid milestoneId,
        MilestoneAcceptRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ProjectOwner)
            return Forbidden("Only the Project Owner may accept milestones.");

        if (request is null)
            return BadRequest("expectedRowVersion is required.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null || snapshot.Milestones.All(m => m.MilestoneId != milestoneId))
            return Results.NotFound();

        var workspace = services.GetService<IMilestoneExecutionWorkspace>();
        if (workspace is null)
            return Unavailable();

        var current = await workspace.GetAsync(projectId, milestoneId, cancellationToken);
        if (current is null)
            return Results.NotFound();

        // Open task-linked quality issues cannot be closed by milestone sign-off (M5-05 / M6-15).
        var quality = services.GetService<ITaskQualityIssueWorkspace>();
        var planning = services.GetService<ITaskPlanningReadClient>();
        if (quality is not null && planning is not null)
        {
            var tasks = await planning.ListTasksAsync(projectId, milestoneId, gate.Actor, cancellationToken);
            foreach (var task in tasks)
            {
                var state = quality.GetOrCreate(
                    task.TaskId, task.ProjectId, task.MilestoneId, task.PublishedToOwner);
                if (state.IsOpen)
                {
                    var denied = TaskQualityIssueService.RejectCloseViaMilestoneSignOff(state);
                    return QualityIssueHttp.ToFailureResult(denied.Error!);
                }
            }
        }

        var accepted = MilestoneLifecycleService.Transition(
            current,
            MilestoneStatus.CompletedAccepted,
            request.ExpectedRowVersion);

        if (!accepted.IsSuccess)
            return ExecFailure(accepted.Error!);

        workspace.Save(accepted.Value!.State);
        var next = accepted.Value.State;
        return Results.Ok(new MilestoneExecutionDto(
            next.MilestoneId,
            next.ProjectId,
            next.Status.ToString(),
            next.IsLocked,
            next.RowVersion));
    }

    private static async Task<IResult> CreateDownloadGrant(
        Guid assetId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var actorGate = await SyntheticActorEndpointGate.ResolveActorAsync(httpContext, actorFactory);
        if (actorGate.Error is not null)
            return actorGate.Error;

        var workspace = services.GetService<IEvidenceMediaWorkspace>();
        if (workspace is null)
            return Unavailable();

        var asset = await workspace.GetAssetAsync(assetId, cancellationToken);
        if (asset is null)
            return Results.NotFound();

        var grant = PrivateObjectAccessPolicy.AuthorizeDownload(
            actorGate.Actor!,
            asset,
            DateTimeOffset.UtcNow);

        if (!grant.IsSuccess)
            return MediaFailure(grant.Error!);

        return Results.Ok(new MediaDownloadGrantDto(
            grant.Value!.FileAssetId,
            grant.Value.ActorUserId,
            grant.Value.ExpiresAt,
            grant.Value.Purpose));
    }

    private static MediaUploadSessionDto ToIntentDto(MediaUploadIntent intent) =>
        new(
            intent.Id,
            intent.ProjectId,
            intent.TaskId,
            intent.IntendedMimeType,
            intent.IntendedSizeBytes,
            intent.Status.ToString(),
            intent.AttemptCount);

    private static IResult MediaFailure(MediaError error)
    {
        var status = error.Code switch
        {
            MediaErrorCode.ActorNotInScope => StatusCodes.Status403Forbidden,
            MediaErrorCode.UnauthorizedDownload => StatusCodes.Status403Forbidden,
            MediaErrorCode.EvidenceAlreadySubmitted => StatusCodes.Status409Conflict,
            MediaErrorCode.IntentNotPending => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };

        return Results.Json(
            new
            {
                title = "Evidence media rejected",
                status,
                code = error.Code,
                detail = error.Message
            },
            statusCode: status);
    }

    private static IResult ExecFailure(ExecutionError error)
    {
        var status = error.Code switch
        {
            ExecutionErrorCode.StaleRevision => StatusCodes.Status409Conflict,
            ExecutionErrorCode.InvalidTransition => StatusCodes.Status409Conflict,
            ExecutionErrorCode.MilestoneLocked => StatusCodes.Status409Conflict,
            ExecutionErrorCode.AssignmentRequired => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };

        return Results.Json(
            new
            {
                title = "Execution mutation rejected",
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
