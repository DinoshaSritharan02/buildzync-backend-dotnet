using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.HandoverReviews;

/// <summary>
/// M8-01 versioned handover checklist/package assembly, PM publication, Owner return/ack.
/// Upload ≠ publish. Rejected revisions open a new package version. Private docs stay private.
/// </summary>
public static class HandoverService
{
    public static readonly string[] DefaultChecklistCodes =
    [
        "KEYS",
        "WARRANTY_PACK",
        "AS_BUILT",
        "COMPLETION_CERT"
    ];

    public static HandoverResult<DigitalHandover> CreateDraft(
        ActorContext pm,
        Guid projectId,
        DateTimeOffset createdAt,
        Guid? handoverId = null)
    {
        var scope = HandoverActorScopePolicy.EnsureAssignedPm(pm, projectId);
        if (!scope.IsSuccess)
            return FailPackage(scope.Error!);

        var checklist = DefaultChecklistCodes
            .Select((code, i) => new HandoverChecklistItem(
                Guid.NewGuid(),
                code,
                TitleFor(code),
                IsRequired: true,
                IsCompleted: false,
                CompletedAt: null))
            .ToList();

        return HandoverResult<DigitalHandover>.Ok(
            new DigitalHandover(
                handoverId ?? Guid.NewGuid(),
                projectId,
                HandoverStatus.Draft,
                PackageVersion: 1,
                pm.UserId,
                CompletionFileAssetId: null,
                WarrantyFileAssetId: null,
                KeysHandedOverDate: null,
                FinalPaymentCleared: false,
                ReturnReason: null,
                SubmittedAt: null,
                AcceptedByOwnerAt: null,
                AcknowledgedByOwnerUserId: null,
                IsFinalLocked: false,
                RowVersion: 1,
                createdAt,
                checklist,
                PrivateDocuments: []));
    }

    public static HandoverResult<DigitalHandover> CompleteChecklistItem(
        ActorContext pm,
        DigitalHandover package,
        string checklistCode,
        DateTimeOffset completedAt)
    {
        var scope = HandoverActorScopePolicy.EnsureAssignedPm(pm, package.ProjectId);
        if (!scope.IsSuccess)
            return FailPackage(scope.Error!);

        if (package.Status is not (HandoverStatus.Draft or HandoverStatus.ReturnedForRectification))
        {
            return HandoverResult<DigitalHandover>.Fail(
                HandoverErrorCode.InvalidState,
                $"Checklist can only be updated in Draft/Returned packages; was {package.Status}.");
        }

        var found = false;
        var nextItems = package.Checklist.Select(item =>
        {
            if (!string.Equals(item.Code, checklistCode, StringComparison.OrdinalIgnoreCase))
                return item;

            found = true;
            return item with { IsCompleted = true, CompletedAt = completedAt };
        }).ToList();

        if (!found)
        {
            return HandoverResult<DigitalHandover>.Fail(
                HandoverErrorCode.ValidationFailed,
                $"Unknown checklist code '{checklistCode}'.");
        }

        return HandoverResult<DigitalHandover>.Ok(package with
        {
            Checklist = nextItems,
            RowVersion = package.RowVersion + 1
        });
    }

    public static HandoverResult<DigitalHandover> AttachPrivateDocument(
        ActorContext pm,
        DigitalHandover package,
        string documentRole,
        string objectKey,
        string mimeType,
        long sizeBytes,
        Guid? fileAssetId = null)
    {
        var scope = HandoverActorScopePolicy.EnsureAssignedPm(pm, package.ProjectId);
        if (!scope.IsSuccess)
            return FailPackage(scope.Error!);

        if (package.Status is not (HandoverStatus.Draft or HandoverStatus.ReturnedForRectification))
        {
            return HandoverResult<DigitalHandover>.Fail(
                HandoverErrorCode.InvalidState,
                $"Documents can only be attached in Draft/Returned packages; was {package.Status}.");
        }

        var key = ValidatePrivateObjectKey(objectKey);
        if (!key.IsSuccess)
            return FailPackage(key.Error!);

        if (string.IsNullOrWhiteSpace(documentRole) || sizeBytes <= 0)
        {
            return HandoverResult<DigitalHandover>.Fail(
                HandoverErrorCode.ValidationFailed,
                "document_role and size_bytes are required.");
        }

        var assetId = fileAssetId ?? Guid.NewGuid();
        var doc = new HandoverPackageDocument(
            assetId, documentRole.Trim(), key.Value!, mimeType.Trim(), sizeBytes);

        var docs = package.PrivateDocuments
            .Where(d => !string.Equals(d.DocumentRole, doc.DocumentRole, StringComparison.OrdinalIgnoreCase))
            .Append(doc)
            .ToList();

        var next = package with
        {
            PrivateDocuments = docs,
            CompletionFileAssetId = string.Equals(doc.DocumentRole, "CompletionCertificate", StringComparison.OrdinalIgnoreCase)
                ? assetId
                : package.CompletionFileAssetId,
            WarrantyFileAssetId = string.Equals(doc.DocumentRole, "WarrantyPack", StringComparison.OrdinalIgnoreCase)
                ? assetId
                : package.WarrantyFileAssetId,
            RowVersion = package.RowVersion + 1
        };

        return HandoverResult<DigitalHandover>.Ok(next);
    }

    /// <summary>
    /// PM publication to Owner. Uploading files alone is insufficient — checklist + required evidence needed.
    /// </summary>
    public static HandoverResult<HandoverChange> PublishToOwner(
        ActorContext pm,
        DigitalHandover package,
        DateTimeOffset submittedAt,
        Guid? eventId = null)
    {
        var scope = HandoverActorScopePolicy.EnsureAssignedPm(pm, package.ProjectId);
        if (!scope.IsSuccess)
            return FailChange(scope.Error!);

        if (package.IsFinalLocked)
        {
            return HandoverResult<HandoverChange>.Fail(
                HandoverErrorCode.FinalRevisionImmutable,
                "Final handover revision is immutable after project COMPLETE.");
        }

        if (package.Status is not (HandoverStatus.Draft or HandoverStatus.ReturnedForRectification))
        {
            return HandoverResult<HandoverChange>.Fail(
                HandoverErrorCode.InvalidState,
                $"Cannot publish from status {package.Status}.");
        }

        if (package.PrivateDocuments.Count == 0)
        {
            return HandoverResult<HandoverChange>.Fail(
                HandoverErrorCode.UploadNotPublish,
                "Upload != Publish: attach required private package documents before publish.");
        }

        if (package.CompletionFileAssetId is null || package.WarrantyFileAssetId is null)
        {
            return HandoverResult<HandoverChange>.Fail(
                HandoverErrorCode.UploadNotPublish,
                "Upload != Publish: CompletionCertificate and WarrantyPack documents are required before publish.");
        }

        var incomplete = package.Checklist.Where(c => c.IsRequired && !c.IsCompleted).Select(c => c.Code).ToList();
        if (incomplete.Count > 0)
        {
            return HandoverResult<HandoverChange>.Fail(
                HandoverErrorCode.ChecklistIncomplete,
                $"Required checklist incomplete: {string.Join(", ", incomplete)}.");
        }

        var eventType = package.Status == HandoverStatus.ReturnedForRectification
            ? HandoverEventType.Resubmitted
            : HandoverEventType.Submitted;

        var next = package with
        {
            Status = HandoverStatus.SubmittedToOwner,
            SubmittedAt = submittedAt,
            ReturnReason = null,
            HandedOverByPmUserId = pm.UserId,
            RowVersion = package.RowVersion + 1
        };

        return HandoverResult<HandoverChange>.Ok(
            new HandoverChange(next, NewEvent(next, eventType, pm.UserId, null, submittedAt, eventId)));
    }

    public static HandoverResult<HandoverChange> OwnerReturn(
        ActorContext owner,
        DigitalHandover package,
        string returnReason,
        DateTimeOffset returnedAt,
        Guid? eventId = null)
    {
        var scope = HandoverActorScopePolicy.EnsureAssignedOwner(owner, package.ProjectId);
        if (!scope.IsSuccess)
            return FailChange(scope.Error!);

        if (package.Status != HandoverStatus.SubmittedToOwner)
        {
            return HandoverResult<HandoverChange>.Fail(
                HandoverErrorCode.InvalidState,
                $"Owner can return only SubmittedToOwner packages; was {package.Status}.");
        }

        if (string.IsNullOrWhiteSpace(returnReason))
        {
            return HandoverResult<HandoverChange>.Fail(
                HandoverErrorCode.ReturnReasonRequired,
                "return_reason is mandatory when returning a handover package.");
        }

        var next = package with
        {
            Status = HandoverStatus.ReturnedForRectification,
            ReturnReason = returnReason.Trim(),
            RowVersion = package.RowVersion + 1
        };

        return HandoverResult<HandoverChange>.Ok(
            new HandoverChange(
                next,
                NewEvent(next, HandoverEventType.Returned, owner.UserId, next.ReturnReason, returnedAt, eventId)));
    }

    /// <summary>Rejected/returned package opens a new immutable-preserving revision (version + 1).</summary>
    public static HandoverResult<DigitalHandover> OpenCorrectionRevision(
        ActorContext pm,
        DigitalHandover returnedPackage,
        DateTimeOffset createdAt,
        Guid? newHandoverId = null)
    {
        var scope = HandoverActorScopePolicy.EnsureAssignedPm(pm, returnedPackage.ProjectId);
        if (!scope.IsSuccess)
            return FailPackage(scope.Error!);

        if (returnedPackage.IsFinalLocked)
        {
            return HandoverResult<DigitalHandover>.Fail(
                HandoverErrorCode.FinalRevisionImmutable,
                "Final handover revision is immutable after project COMPLETE.");
        }

        if (returnedPackage.Status != HandoverStatus.ReturnedForRectification)
        {
            return HandoverResult<DigitalHandover>.Fail(
                HandoverErrorCode.InvalidState,
                $"Correction revision requires ReturnedForRectification; was {returnedPackage.Status}.");
        }

        var resetChecklist = returnedPackage.Checklist
            .Select(i => i with { IsCompleted = false, CompletedAt = null })
            .ToList();

        return HandoverResult<DigitalHandover>.Ok(returnedPackage with
        {
            Id = newHandoverId ?? Guid.NewGuid(),
            Status = HandoverStatus.Draft,
            PackageVersion = returnedPackage.PackageVersion + 1,
            SubmittedAt = null,
            AcceptedByOwnerAt = null,
            AcknowledgedByOwnerUserId = null,
            IsFinalLocked = false,
            ReturnReason = returnedPackage.ReturnReason,
            CompletionFileAssetId = null,
            WarrantyFileAssetId = null,
            PrivateDocuments = [],
            Checklist = resetChecklist,
            RowVersion = 1,
            CreatedAt = createdAt,
            HandedOverByPmUserId = pm.UserId
        });
    }

    public static HandoverResult<HandoverChange> OwnerAcknowledge(
        ActorContext owner,
        DigitalHandover package,
        DateTimeOffset acknowledgedAt,
        Guid? eventId = null)
    {
        var scope = HandoverActorScopePolicy.EnsureAssignedOwner(owner, package.ProjectId);
        if (!scope.IsSuccess)
            return FailChange(scope.Error!);

        if (package.Status != HandoverStatus.SubmittedToOwner)
        {
            return HandoverResult<HandoverChange>.Fail(
                HandoverErrorCode.InvalidState,
                $"Owner can acknowledge only SubmittedToOwner packages; was {package.Status}.");
        }

        var next = package with
        {
            Status = HandoverStatus.AcceptedCompleted,
            AcceptedByOwnerAt = acknowledgedAt,
            AcknowledgedByOwnerUserId = owner.UserId,
            RowVersion = package.RowVersion + 1
        };

        return HandoverResult<HandoverChange>.Ok(
            new HandoverChange(
                next,
                NewEvent(next, HandoverEventType.OwnerAcknowledged, owner.UserId, null, acknowledgedAt, eventId)));
    }

    public static HandoverResult<object> DenyPrivateDocumentProjection(
        HandoverPackageDocument document) =>
        HandoverResult<object>.Fail(
            HandoverErrorCode.PrivateDocumentDenied,
            $"Private handover document '{document.DocumentRole}' ({document.ObjectKey}) cannot be projected to Owner/Admin payloads.");

    private static string TitleFor(string code) => code switch
    {
        "KEYS" => "Physical keys handed over",
        "WARRANTY_PACK" => "Warranty / as-built pack attached",
        "AS_BUILT" => "As-built drawings included",
        "COMPLETION_CERT" => "Completion certificate attached",
        _ => code
    };

    private static HandoverResult<string> ValidatePrivateObjectKey(string objectKey)
    {
        if (string.IsNullOrWhiteSpace(objectKey) ||
            objectKey.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            objectKey.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return HandoverResult<string>.Fail(
                HandoverErrorCode.PublicUrlForbidden,
                "object_key must be a private storage key, not a public URL.");
        }

        return HandoverResult<string>.Ok(objectKey.Trim());
    }

    private static HandoverEvent NewEvent(
        DigitalHandover package,
        HandoverEventType type,
        Guid actorUserId,
        string? reason,
        DateTimeOffset occurredAt,
        Guid? eventId) =>
        new(
            eventId ?? Guid.NewGuid(),
            package.Id,
            package.ProjectId,
            type,
            actorUserId,
            reason,
            EvidenceFileId: null,
            package.PackageVersion,
            occurredAt);

    private static HandoverResult<DigitalHandover> FailPackage(HandoverError error) =>
        HandoverResult<DigitalHandover>.Fail(error.Code, error.Message);

    private static HandoverResult<HandoverChange> FailChange(HandoverError error) =>
        HandoverResult<HandoverChange>.Fail(error.Code, error.Message);
}
