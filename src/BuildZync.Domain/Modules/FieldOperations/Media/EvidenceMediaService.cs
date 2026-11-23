using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.FieldOperations.Media;

/// <summary>
/// Evidence/photo/media intent + versioned file metadata (M5-02).
/// Upload retries do not create task evidence (no false submit).
/// </summary>
public static class EvidenceMediaService
{
    public static MediaResult<MediaUploadIntent> CreateUploadIntent(
        ActorContext actor,
        Guid projectId,
        Guid? taskId,
        string mimeType,
        long sizeBytes,
        DateTimeOffset createdAt,
        Guid? intentId = null)
    {
        var scope = EnsureFieldUploader(actor, projectId);
        if (!scope.IsSuccess)
            return MediaResult<MediaUploadIntent>.Fail(scope.Error!.Code, scope.Error.Message);

        var validation = MediaValidationRules.Validate(mimeType, sizeBytes);
        if (!validation.IsSuccess)
            return MediaResult<MediaUploadIntent>.Fail(validation.Error!.Code, validation.Error.Message);

        var (safeMime, safeSize) = validation.Value!;
        var intent = new MediaUploadIntent(
            intentId ?? Guid.NewGuid(),
            projectId,
            taskId,
            actor.UserId,
            safeMime,
            safeSize,
            MediaUploadIntentStatus.Pending,
            AttemptCount: 1,
            createdAt);

        return MediaResult<MediaUploadIntent>.Ok(intent);
    }

    /// <summary>Network/upload retry — bumps attempt count; does not submit evidence.</summary>
    public static MediaResult<MediaUploadIntent> RetryUploadIntent(MediaUploadIntent intent)
    {
        if (intent.Status != MediaUploadIntentStatus.Pending &&
            intent.Status != MediaUploadIntentStatus.Failed)
        {
            return MediaResult<MediaUploadIntent>.Fail(
                MediaErrorCode.IntentNotPending,
                $"Intent '{intent.Id}' is {intent.Status}; cannot retry.");
        }

        var retried = intent with
        {
            Status = MediaUploadIntentStatus.Pending,
            AttemptCount = intent.AttemptCount + 1
        };

        return MediaResult<MediaUploadIntent>.Ok(retried);
    }

    public static MediaResult<(MediaUploadIntent Intent, FileAsset Asset)> CompleteUpload(
        MediaUploadIntent intent,
        string objectKey,
        string sha256,
        FileAccessClass accessClass,
        Guid? organisationId,
        DateTimeOffset completedAt,
        Guid? fileAssetId = null)
    {
        if (intent.Status != MediaUploadIntentStatus.Pending)
        {
            return MediaResult<(MediaUploadIntent, FileAsset)>.Fail(
                MediaErrorCode.IntentNotPending,
                $"Intent '{intent.Id}' is {intent.Status}; expected Pending.");
        }

        if (string.IsNullOrWhiteSpace(objectKey) ||
            objectKey.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            objectKey.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return MediaResult<(MediaUploadIntent, FileAsset)>.Fail(
                MediaErrorCode.PublicUrlForbidden,
                "object_key must be a private storage key, not a public URL.");
        }

        var asset = new FileAsset(
            fileAssetId ?? Guid.NewGuid(),
            intent.ProjectId,
            organisationId,
            intent.UploadedByUserId,
            objectKey,
            intent.IntendedMimeType,
            intent.IntendedSizeBytes,
            sha256,
            accessClass,
            FileStorageState.Active,
            completedAt);

        var completed = intent with
        {
            Status = MediaUploadIntentStatus.Completed,
            CompletedFileAssetId = asset.Id
        };

        return MediaResult<(MediaUploadIntent, FileAsset)>.Ok((completed, asset));
    }

    public static MediaResult<TaskEvidence> SubmitTaskEvidence(
        ActorContext actor,
        MediaUploadIntent completedIntent,
        FileAsset asset,
        Guid taskId,
        int evidenceVersion,
        DateTimeOffset submittedAt,
        IReadOnlyList<TaskEvidence> existingForIntent,
        Guid? evidenceId = null)
    {
        var scope = EnsureFieldUploader(actor, completedIntent.ProjectId);
        if (!scope.IsSuccess)
            return MediaResult<TaskEvidence>.Fail(scope.Error!.Code, scope.Error.Message);

        if (completedIntent.Status != MediaUploadIntentStatus.Completed ||
            completedIntent.CompletedFileAssetId != asset.Id)
        {
            return MediaResult<TaskEvidence>.Fail(
                MediaErrorCode.IntentNotPending,
                "Evidence submit requires a completed upload intent bound to the file asset.");
        }

        if (existingForIntent.Any(e => e.UploadIntentId == completedIntent.Id))
        {
            return MediaResult<TaskEvidence>.Fail(
                MediaErrorCode.EvidenceAlreadySubmitted,
                $"Intent '{completedIntent.Id}' already produced task evidence; retry must not false-submit.");
        }

        if (completedIntent.TaskId is Guid intentTask && intentTask != taskId)
        {
            return MediaResult<TaskEvidence>.Fail(
                MediaErrorCode.ActorNotInScope,
                "Intent task_id does not match evidence task_id.");
        }

        var evidence = new TaskEvidence(
            evidenceId ?? Guid.NewGuid(),
            taskId,
            completedIntent.ProjectId,
            asset.Id,
            actor.UserId,
            evidenceVersion,
            EvidenceReviewState.Submitted,
            submittedAt,
            completedIntent.Id);

        return MediaResult<TaskEvidence>.Ok(evidence);
    }

    private static MediaResult<ActorContext> EnsureFieldUploader(ActorContext actor, Guid projectId)
    {
        if (actor.Role is not (ActorRole.SiteSupervisor or ActorRole.ContractorPm))
        {
            return MediaResult<ActorContext>.Fail(
                MediaErrorCode.ActorNotInScope,
                $"Role {actor.Role} cannot upload field evidence media.");
        }

        if (actor.Role == ActorRole.SiteSupervisor && !actor.IsAssignedTo(projectId))
        {
            return MediaResult<ActorContext>.Fail(
                MediaErrorCode.ActorNotInScope,
                $"Supervisor '{actor.UserId}' is not assigned to project '{projectId}'.");
        }

        if (actor.Role == ActorRole.ContractorPm &&
            !actor.IsAssignedTo(projectId) &&
            actor.OrganisationId is null)
        {
            return MediaResult<ActorContext>.Fail(
                MediaErrorCode.ActorNotInScope,
                $"PM '{actor.UserId}' lacks project/org scope for uploads.");
        }

        return MediaResult<ActorContext>.Ok(actor);
    }
}
