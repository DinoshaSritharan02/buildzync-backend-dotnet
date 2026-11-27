using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.Documents;

/// <summary>
/// M6-05 documents/drawings: upload/revision, PM publication, acknowledgement.
/// Upload ≠ Publish. Prior revisions remain immutable. Owner sees published only.
/// </summary>
public static class DocumentService
{
    public static DocumentsResult<DocumentRegisterResult> RegisterOrRevise(
        ActorContext pm,
        Guid projectId,
        string title,
        string docCode,
        DocumentCategory category,
        string revisionCode,
        string objectKey,
        string mimeType,
        long sizeBytes,
        bool requiresOwnerAcknowledgement,
        DateTimeOffset now,
        IReadOnlyList<ProjectDocument> existingDocuments,
        IReadOnlyList<DocumentRevision> existingRevisions,
        Guid? documentId = null,
        Guid? revisionId = null,
        Guid? fileAssetId = null)
    {
        var scope = DocumentActorScopePolicy.EnsureAssignedPm(pm, projectId);
        if (!scope.IsSuccess)
            return FailRegister(scope.Error!);

        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(docCode) ||
            string.IsNullOrWhiteSpace(revisionCode))
        {
            return DocumentsResult<DocumentRegisterResult>.Fail(
                DocumentsErrorCode.ValidationFailed,
                "title, doc_code and revision_code are required.");
        }

        var file = DocumentValidationRules.Validate(mimeType, sizeBytes);
        if (!file.IsSuccess)
            return FailRegister(file.Error!);

        var key = DocumentValidationRules.ValidatePrivateObjectKey(objectKey);
        if (!key.IsSuccess)
            return FailRegister(key.Error!);

        var normalisedCode = docCode.Trim();
        var normalisedRev = revisionCode.Trim();
        var existing = existingDocuments.FirstOrDefault(d =>
            d.ProjectId == projectId &&
            string.Equals(d.DocCode, normalisedCode, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            if (existingRevisions.Any(r =>
                    r.DocumentId == existing.Id &&
                    string.Equals(r.RevisionCode, normalisedRev, StringComparison.OrdinalIgnoreCase)))
            {
                return DocumentsResult<DocumentRegisterResult>.Fail(
                    DocumentsErrorCode.DuplicateRevision,
                    $"Revision '{normalisedRev}' already exists for document '{existing.DocCode}'.");
            }

            var prior = existingRevisions
                .Where(r => r.DocumentId == existing.Id)
                .OrderBy(r => r.CreatedAt)
                .ToList();

            var nextRevision = NewRevision(
                existing.Id, projectId, normalisedRev, key.Value!, file.Value!.MimeType, file.Value.SizeBytes,
                pm.UserId, now, revisionId, fileAssetId);

            var updatedDoc = existing with
            {
                Title = title.Trim(),
                Category = category,
                CurrentRevisionLabel = normalisedRev,
                RequiresOwnerAcknowledgement = requiresOwnerAcknowledgement,
                AcknowledgedByOwnerAt = null,
                OwnerPublicationStatus = OwnerPublicationStatus.Internal,
                UpdatedAt = now,
                Status = DocumentLifecycleStatus.Current
            };

            return DocumentsResult<DocumentRegisterResult>.Ok(
                new DocumentRegisterResult(updatedDoc, nextRevision, prior));
        }

        var newDocId = documentId ?? Guid.NewGuid();
        var document = new ProjectDocument(
            newDocId,
            projectId,
            category,
            title.Trim(),
            normalisedCode,
            normalisedRev,
            DocumentLifecycleStatus.Current,
            pm.UserId,
            requiresOwnerAcknowledgement,
            AcknowledgedByOwnerAt: null,
            OwnerPublicationStatus.Internal,
            now,
            now);

        var revision = NewRevision(
            newDocId, projectId, normalisedRev, key.Value!, file.Value!.MimeType, file.Value.SizeBytes,
            pm.UserId, now, revisionId, fileAssetId);

        return DocumentsResult<DocumentRegisterResult>.Ok(
            new DocumentRegisterResult(document, revision, PriorRevisions: []));
    }

    /// <summary>Tech check — Reviewed ≠ Published.</summary>
    public static DocumentsResult<DocumentRevision> MarkReviewed(
        ActorContext pm,
        ProjectDocument document,
        DocumentRevision revision)
    {
        var scope = DocumentActorScopePolicy.EnsureAssignedPm(pm, document.ProjectId);
        if (!scope.IsSuccess)
            return DocumentsResult<DocumentRevision>.Fail(scope.Error!.Code, scope.Error.Message);

        if (revision.DocumentId != document.Id)
        {
            return DocumentsResult<DocumentRevision>.Fail(
                DocumentsErrorCode.ValidationFailed,
                "Revision does not belong to document.");
        }

        if (revision.PublicationState != DocumentPublicationState.Internal)
        {
            return DocumentsResult<DocumentRevision>.Fail(
                DocumentsErrorCode.InvalidState,
                $"Cannot review revision in publication state {revision.PublicationState}.");
        }

        if (revision.ReviewState is not (DocumentReviewState.Draft or DocumentReviewState.Submitted))
        {
            return DocumentsResult<DocumentRevision>.Fail(
                DocumentsErrorCode.InvalidState,
                $"Cannot mark reviewed from review state {revision.ReviewState}.");
        }

        return DocumentsResult<DocumentRevision>.Ok(
            revision with { ReviewState = DocumentReviewState.Reviewed });
    }

    /// <summary>
    /// PM publication to Owner. Upload/register alone never publishes.
    /// Prior published revision on the same document becomes Superseded.
    /// </summary>
    public static DocumentsResult<(ProjectDocument Document, DocumentRevision Published, IReadOnlyList<DocumentRevision> AllRevisions)> PublishToOwner(
        ActorContext pm,
        ProjectDocument document,
        DocumentRevision revision,
        IReadOnlyList<DocumentRevision> siblingRevisions,
        DateTimeOffset publishedAt)
    {
        var scope = DocumentActorScopePolicy.EnsureAssignedPm(pm, document.ProjectId);
        if (!scope.IsSuccess)
            return FailPublish(scope.Error!);

        if (revision.DocumentId != document.Id)
        {
            return DocumentsResult<(ProjectDocument, DocumentRevision, IReadOnlyList<DocumentRevision>)>.Fail(
                DocumentsErrorCode.ValidationFailed,
                "Revision does not belong to document.");
        }

        if (revision.PublicationState != DocumentPublicationState.Internal)
        {
            return DocumentsResult<(ProjectDocument, DocumentRevision, IReadOnlyList<DocumentRevision>)>.Fail(
                DocumentsErrorCode.InvalidState,
                $"Only Internal revisions can be published; was {revision.PublicationState}.");
        }

        if (revision.ReviewState != DocumentReviewState.Reviewed)
        {
            return DocumentsResult<(ProjectDocument, DocumentRevision, IReadOnlyList<DocumentRevision>)>.Fail(
                DocumentsErrorCode.UploadNotPublish,
                "Upload != Publish: mark Reviewed (tech check) before Publish to Owner.");
        }

        var published = revision with
        {
            PublicationState = DocumentPublicationState.Published,
            PublishedByPmUserId = pm.UserId,
            PublishedAt = publishedAt,
            AcknowledgedByOwnerAt = null
        };

        var others = siblingRevisions
            .Where(r => r.Id != revision.Id && r.DocumentId == document.Id)
            .Select(r => r.PublicationState == DocumentPublicationState.Published
                ? r with { PublicationState = DocumentPublicationState.Superseded }
                : r)
            .ToList();

        others.Add(published);

        var nextDoc = document with
        {
            CurrentRevisionLabel = published.RevisionCode,
            OwnerPublicationStatus = OwnerPublicationStatus.Published,
            AcknowledgedByOwnerAt = null,
            UpdatedAt = publishedAt,
            Status = DocumentLifecycleStatus.Current
        };

        return DocumentsResult<(ProjectDocument, DocumentRevision, IReadOnlyList<DocumentRevision>)>.Ok(
            (nextDoc, published, others));
    }

    public static DocumentsResult<(ProjectDocument Document, DocumentRevision Revision)> Withdraw(
        ActorContext pm,
        ProjectDocument document,
        DocumentRevision publishedRevision,
        DateTimeOffset withdrawnAt)
    {
        var scope = DocumentActorScopePolicy.EnsureAssignedPm(pm, document.ProjectId);
        if (!scope.IsSuccess)
            return DocumentsResult<(ProjectDocument, DocumentRevision)>.Fail(
                scope.Error!.Code, scope.Error.Message);

        if (publishedRevision.PublicationState != DocumentPublicationState.Published)
        {
            return DocumentsResult<(ProjectDocument, DocumentRevision)>.Fail(
                DocumentsErrorCode.InvalidState,
                $"Only Published revisions can be withdrawn; was {publishedRevision.PublicationState}.");
        }

        var withdrawn = publishedRevision with
        {
            PublicationState = DocumentPublicationState.Withdrawn
        };

        var nextDoc = document with
        {
            OwnerPublicationStatus = OwnerPublicationStatus.Withdrawn,
            UpdatedAt = withdrawnAt
        };

        return DocumentsResult<(ProjectDocument, DocumentRevision)>.Ok((nextDoc, withdrawn));
    }

    /// <summary>Soft-delete document (lifecycle Void) — forensic row retained; Owner projection drops.</summary>
    public static DocumentsResult<(ProjectDocument Document, IReadOnlyList<DocumentRevision> Revisions)> MarkVoid(
        ActorContext pm,
        ProjectDocument document,
        IReadOnlyList<DocumentRevision> revisions,
        DateTimeOffset voidedAt)
    {
        var scope = DocumentActorScopePolicy.EnsureAssignedPm(pm, document.ProjectId);
        if (!scope.IsSuccess)
            return DocumentsResult<(ProjectDocument, IReadOnlyList<DocumentRevision>)>.Fail(
                scope.Error!.Code, scope.Error.Message);

        if (document.Status == DocumentLifecycleStatus.Void)
        {
            return DocumentsResult<(ProjectDocument, IReadOnlyList<DocumentRevision>)>.Fail(
                DocumentsErrorCode.InvalidState,
                "Document is already Void.");
        }

        var nextRevisions = revisions
            .Select(r => r.PublicationState == DocumentPublicationState.Published
                ? r with { PublicationState = DocumentPublicationState.Withdrawn }
                : r)
            .ToList();

        var nextDoc = document with
        {
            Status = DocumentLifecycleStatus.Void,
            OwnerPublicationStatus = OwnerPublicationStatus.Withdrawn,
            UpdatedAt = voidedAt
        };

        return DocumentsResult<(ProjectDocument, IReadOnlyList<DocumentRevision>)>.Ok((nextDoc, nextRevisions));
    }

    /// <summary>Return current internal revision to Draft with reason (Reviewed ≠ Published).</summary>
    public static DocumentsResult<(ProjectDocument Document, DocumentRevision Revision)> ReturnToDraft(
        ActorContext pm,
        ProjectDocument document,
        DocumentRevision revision,
        string reason,
        DateTimeOffset returnedAt)
    {
        var scope = DocumentActorScopePolicy.EnsureAssignedPm(pm, document.ProjectId);
        if (!scope.IsSuccess)
            return DocumentsResult<(ProjectDocument, DocumentRevision)>.Fail(
                scope.Error!.Code, scope.Error.Message);

        if (string.IsNullOrWhiteSpace(reason))
        {
            return DocumentsResult<(ProjectDocument, DocumentRevision)>.Fail(
                DocumentsErrorCode.ValidationFailed,
                "returnReason is required.");
        }

        if (revision.DocumentId != document.Id)
        {
            return DocumentsResult<(ProjectDocument, DocumentRevision)>.Fail(
                DocumentsErrorCode.ValidationFailed,
                "Revision does not belong to document.");
        }

        if (revision.PublicationState == DocumentPublicationState.Published)
        {
            return DocumentsResult<(ProjectDocument, DocumentRevision)>.Fail(
                DocumentsErrorCode.InvalidState,
                "Published revisions must be withdrawn before return-to-draft.");
        }

        if (revision.ReviewState is not (DocumentReviewState.Submitted or DocumentReviewState.Reviewed))
        {
            return DocumentsResult<(ProjectDocument, DocumentRevision)>.Fail(
                DocumentsErrorCode.InvalidState,
                $"Cannot return revision from review state {revision.ReviewState}.");
        }

        _ = reason;
        _ = returnedAt;
        var returned = revision with { ReviewState = DocumentReviewState.Returned };
        var nextDoc = document with { UpdatedAt = returnedAt };
        return DocumentsResult<(ProjectDocument, DocumentRevision)>.Ok((nextDoc, returned));
    }

    /// <summary>Owner receipt acknowledgement — not technical certification.</summary>
    public static DocumentsResult<(ProjectDocument Document, DocumentRevision Revision)> Acknowledge(
        ActorContext owner,
        ProjectDocument document,
        DocumentRevision publishedRevision,
        DateTimeOffset acknowledgedAt)
    {
        var scope = DocumentActorScopePolicy.EnsureAssignedOwner(owner, document.ProjectId);
        if (!scope.IsSuccess)
            return DocumentsResult<(ProjectDocument, DocumentRevision)>.Fail(
                scope.Error!.Code, scope.Error.Message);

        if (!document.RequiresOwnerAcknowledgement)
        {
            return DocumentsResult<(ProjectDocument, DocumentRevision)>.Fail(
                DocumentsErrorCode.AcknowledgementNotRequired,
                "Document does not require Owner acknowledgement.");
        }

        if (publishedRevision.PublicationState != DocumentPublicationState.Published ||
            document.OwnerPublicationStatus != OwnerPublicationStatus.Published)
        {
            return DocumentsResult<(ProjectDocument, DocumentRevision)>.Fail(
                DocumentsErrorCode.UnpublishedRevision,
                "Owner can acknowledge only the currently Published revision.");
        }

        var nextRevision = publishedRevision with { AcknowledgedByOwnerAt = acknowledgedAt };
        var nextDoc = document with
        {
            AcknowledgedByOwnerAt = acknowledgedAt,
            UpdatedAt = acknowledgedAt
        };

        return DocumentsResult<(ProjectDocument, DocumentRevision)>.Ok((nextDoc, nextRevision));
    }

    private static DocumentRevision NewRevision(
        Guid documentId,
        Guid projectId,
        string revisionCode,
        string objectKey,
        string mimeType,
        long sizeBytes,
        Guid uploadedByUserId,
        DateTimeOffset now,
        Guid? revisionId,
        Guid? fileAssetId) =>
        new(
            revisionId ?? Guid.NewGuid(),
            documentId,
            projectId,
            revisionCode,
            fileAssetId ?? Guid.NewGuid(),
            objectKey,
            mimeType,
            sizeBytes,
            uploadedByUserId,
            DocumentReviewState.Draft,
            DocumentPublicationState.Internal,
            PublishedByPmUserId: null,
            PublishedAt: null,
            AcknowledgedByOwnerAt: null,
            now);

    private static DocumentsResult<DocumentRegisterResult> FailRegister(DocumentsError error) =>
        DocumentsResult<DocumentRegisterResult>.Fail(error.Code, error.Message);

    private static DocumentsResult<(ProjectDocument, DocumentRevision, IReadOnlyList<DocumentRevision>)> FailPublish(
        DocumentsError error) =>
        DocumentsResult<(ProjectDocument, DocumentRevision, IReadOnlyList<DocumentRevision>)>.Fail(
            error.Code, error.Message);
}
