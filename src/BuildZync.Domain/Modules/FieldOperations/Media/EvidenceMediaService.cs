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

        var validatedKey = ValidatePrivateObjectKey(objectKey);
        if (!validatedKey.IsSuccess)
        {
            return MediaResult<(MediaUploadIntent, FileAsset)>.Fail(
                validatedKey.Error!.Code,
                validatedKey.Error.Message);
        }

        var asset = new FileAsset(
            fileAssetId ?? Guid.NewGuid(),
            intent.ProjectId,
            organisationId,
            intent.UploadedByUserId,
            validatedKey.Value!,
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

    /// <summary>
    /// Idempotent completion supporting retries only when object_key and SHA-256 exactly match
    /// an already-completed asset for the intent; rejects namespace violations or conflicting hashes.
    /// </summary>
    public static MediaResult<(MediaUploadIntent Intent, FileAsset Asset, bool WasReplay)> CompleteUploadIdempotent(
        MediaUploadIntent intent,
        FileAsset? existingAsset,
        string objectKey,
        string sha256,
        FileAccessClass accessClass,
        Guid? organisationId,
        DateTimeOffset completedAt,
        Guid? fileAssetId = null)
    {
        var keyCheck = ValidateNamespacedObjectKey(objectKey, intent.ProjectId, organisationId, accessClass);
        if (!keyCheck.IsSuccess)
        {
            return MediaResult<(MediaUploadIntent, FileAsset, bool)>.Fail(
                keyCheck.Error!.Code,
                keyCheck.Error.Message);
        }

        var shaCheck = ValidateSha256Hex(sha256);
        if (!shaCheck.IsSuccess)
        {
            return MediaResult<(MediaUploadIntent, FileAsset, bool)>.Fail(
                shaCheck.Error!.Code,
                shaCheck.Error.Message);
        }

        if (intent.Status == MediaUploadIntentStatus.Completed && existingAsset is not null)
        {
            var sameAsset = intent.CompletedFileAssetId == existingAsset.Id
                && string.Equals(existingAsset.ObjectKey, keyCheck.Value, StringComparison.Ordinal)
                && string.Equals(existingAsset.Sha256, shaCheck.Value, StringComparison.OrdinalIgnoreCase)
                && existingAsset.AccessClass == accessClass;

            if (!sameAsset)
            {
                return MediaResult<(MediaUploadIntent, FileAsset, bool)>.Fail(
                    MediaErrorCode.IntentNotPending,
                    $"Intent '{intent.Id}' is already Completed with conflicting metadata.");
            }

            return MediaResult<(MediaUploadIntent, FileAsset, bool)>.Ok((intent, existingAsset, true));
        }

        var completed = CompleteUpload(
            intent,
            keyCheck.Value!,
            shaCheck.Value!,
            accessClass,
            organisationId,
            completedAt,
            fileAssetId);

        return completed.IsSuccess
            ? MediaResult<(MediaUploadIntent, FileAsset, bool)>.Ok((completed.Value!.Intent, completed.Value.Asset, false))
            : MediaResult<(MediaUploadIntent, FileAsset, bool)>.Fail(completed.Error!.Code, completed.Error.Message);
    }

    public static MediaResult<string> ValidatePrivateObjectKey(string? objectKey)
    {
        if (string.IsNullOrWhiteSpace(objectKey))
        {
            return MediaResult<string>.Fail(
                MediaErrorCode.PublicUrlForbidden,
                "object_key must be a private storage key, not empty or null.");
        }

        var trimmed = objectKey.Trim();
        if (trimmed.Contains("://", StringComparison.Ordinal)
            || trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith('/'))
        {
            return MediaResult<string>.Fail(
                MediaErrorCode.PublicUrlForbidden,
                "object_key must be a relative private storage key, not a URL or scheme.");
        }

        if (trimmed.Contains('\\', StringComparison.Ordinal)
            || trimmed.Contains('?', StringComparison.Ordinal)
            || trimmed.Contains('#', StringComparison.Ordinal)
            || trimmed.Any(char.IsControl)
            || trimmed.Contains(' ', StringComparison.Ordinal))
        {
            return MediaResult<string>.Fail(
                MediaErrorCode.PublicUrlForbidden,
                "object_key contains illegal characters or query tokens.");
        }

        var segments = trimmed.Split('/');
        if (segments.Any(static segment => segment.Length == 0 || segment is "." or ".."))
        {
            return MediaResult<string>.Fail(
                MediaErrorCode.PublicUrlForbidden,
                "object_key contains empty or path-traversal segments.");
        }

        return MediaResult<string>.Ok(trimmed);
    }

    public static MediaResult<string> ValidateNamespacedObjectKey(
        string? objectKey,
        Guid? projectId,
        Guid? organisationId,
        FileAccessClass accessClass)
    {
        var baseCheck = ValidatePrivateObjectKey(objectKey);
        if (!baseCheck.IsSuccess)
        {
            return baseCheck;
        }

        var key = baseCheck.Value!;
        var allowedPrefix = accessClass switch
        {
            FileAccessClass.ContractorPrivate when organisationId is Guid orgId && orgId != Guid.Empty =>
                $"orgs/{orgId:N}/",
            FileAccessClass.AdminGovernance =>
                "admin/",
            _ when projectId is Guid prjId && prjId != Guid.Empty =>
                $"projects/{prjId:N}/",
            _ => null
        };

        if (allowedPrefix is null || !key.StartsWith(allowedPrefix, StringComparison.Ordinal))
        {
            return MediaResult<string>.Fail(
                MediaErrorCode.ActorNotInScope,
                $"object_key '{key}' violates private namespace boundary.");
        }

        return MediaResult<string>.Ok(key);
    }

    public static MediaResult<string> ValidateSha256Hex(string? sha256)
    {
        if (string.IsNullOrWhiteSpace(sha256))
        {
            return MediaResult<string>.Fail(
                MediaErrorCode.InvalidFileType,
                "sha256 checksum is required.");
        }

        var trimmed = sha256.Trim().ToLowerInvariant();
        if (trimmed.Length != 64 || trimmed.Any(static ch => !Uri.IsHexDigit(ch)))
        {
            return MediaResult<string>.Fail(
                MediaErrorCode.InvalidFileType,
                "sha256 must be a 64-character hexadecimal digest.");
        }

        return MediaResult<string>.Ok(trimmed);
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

        if (actor.Role == ActorRole.ContractorPm && !actor.IsAssignedTo(projectId))
        {
            return MediaResult<ActorContext>.Fail(
                MediaErrorCode.ActorNotInScope,
                $"PM '{actor.UserId}' is not assigned to project '{projectId}'.");
        }

        return MediaResult<ActorContext>.Ok(actor);
    }
}
