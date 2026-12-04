using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations.Media;
using BuildZync.Domain.Modules.PlanningQuality.Execution;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Shared private evidence media upload intent, completion, retry, and download-grant endpoints.
/// Upload retries never create task evidence (no false submit).
/// </summary>
public static class ActiveProjectEvidenceEndpoints
{
    public static IEndpointRouteBuilder MapActiveProjectEvidenceEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost("/v1/files/upload-sessions", CreateUploadSession)
            .WithName("CreateEvidenceUploadSession")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Create a private evidence upload intent (Supervisor/PM).");

        app.MapPost("/v1/files/{assetId:guid}/complete", CompleteUpload)
            .WithName("CompleteEvidenceUpload")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Complete a Pending upload intent; assetId is placeholder until complete returns the real id.");

        app.MapPost("/v1/files/upload-sessions/{intentId:guid}/retry", RetryUploadSession)
            .WithName("RetryEvidenceUploadSession")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Retry a Pending/Failed upload intent (never creates task evidence).");

        app.MapPost("/v1/files/{assetId:guid}/download-grants", CreateDownloadGrant)
            .WithName("CreateEvidenceDownloadGrant")
            .WithTags(ActiveProjectRoleTags.Shared)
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
            return ActiveProjectHttpHelpers.BadRequest("Request body is required.");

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
            return ActiveProjectHttpHelpers.BadRequest("projectId query is required.");

        var client = services.GetService<IActiveProjectReadClient>();
        if (client is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var snapshot = await client.GetSnapshotAsync(resolvedProjectId, actorGate.Actor!, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IEvidenceMediaWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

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
            return ActiveProjectHttpHelpers.Unavailable();

        var intent = await workspace.GetIntentAsync(intentId, cancellationToken);
        if (intent is null)
            return Results.NotFound();

        if (intent.UploadedByUserId != actorGate.Actor!.UserId &&
            actorGate.Actor.Role != ActorRole.ContractorPm)
        {
            return ActiveProjectHttpHelpers.Forbidden("Only the intent owner (or PM) may retry this upload.");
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
            return ActiveProjectHttpHelpers.BadRequest("Request body is required.");

        if (!Enum.TryParse<FileAccessClass>(request.AccessClass, ignoreCase: true, out var accessClass))
            return ActiveProjectHttpHelpers.BadRequest($"Unknown access class '{request.AccessClass}'.");

        var workspace = services.GetService<IEvidenceMediaWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var intent = await workspace.GetIntentAsync(request.IntentId, cancellationToken);
        if (intent is null)
            return Results.NotFound();

        if (intent.UploadedByUserId != actorGate.Actor!.UserId &&
            actorGate.Actor.Role != ActorRole.ContractorPm)
        {
            return ActiveProjectHttpHelpers.Forbidden("Only the intent owner (or PM) may complete this upload.");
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
            return ActiveProjectHttpHelpers.Unavailable();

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

    internal static IResult MediaFailure(MediaError error)
    {
        var status = error.Code switch
        {
            MediaErrorCode.ActorNotInScope => StatusCodes.Status403Forbidden,
            MediaErrorCode.UnauthorizedDownload => StatusCodes.Status403Forbidden,
            MediaErrorCode.EvidenceAlreadySubmitted => StatusCodes.Status409Conflict,
            MediaErrorCode.IntentNotPending => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };

        return ActiveProjectHttpHelpers.DomainError(
            "Evidence media rejected",
            status,
            error.Code.ToString(),
            error.Message);
    }

    internal static IResult ExecFailure(ExecutionError error)
    {
        var status = error.Code switch
        {
            ExecutionErrorCode.StaleRevision => StatusCodes.Status409Conflict,
            ExecutionErrorCode.InvalidTransition => StatusCodes.Status409Conflict,
            ExecutionErrorCode.MilestoneLocked => StatusCodes.Status409Conflict,
            ExecutionErrorCode.AssignmentRequired => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };

        return ActiveProjectHttpHelpers.DomainError(
            "Execution mutation rejected",
            status,
            error.Code.ToString(),
            error.Message);
    }
}
