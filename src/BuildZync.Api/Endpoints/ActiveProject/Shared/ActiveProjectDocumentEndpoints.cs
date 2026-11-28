using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.Documents;
using BuildZync.Contracts.Modules.Documents;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Documents;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Batch-5 document HTTP: register, list, publish, Owner acknowledge (upload ≠ publish).
/// </summary>
public static class ActiveProjectDocumentEndpoints
{
    public static IEndpointRouteBuilder MapActiveProjectDocumentEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/projects/{projectId:guid}/documents", ListDocuments)
            .WithName("ListProjectDocuments")
            .WithTags("ActiveProject-Shared")
            .WithSummary("List project documents; Owner sees published only; ObjectKey never exposed.");

        app.MapGet(
                "/v1/projects/{projectId:guid}/documents/{documentId:guid}",
                GetDocument)
            .WithName("GetProjectDocument")
            .WithTags("ActiveProject-Shared")
            .WithSummary("Get one document; Owner sees published only; ObjectKey never exposed.");

        app.MapPost("/v1/contractor/projects/{projectId:guid}/documents", RegisterDocument)
            .WithName("RegisterProjectDocument")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM registers/revises a document revision (does not publish).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/documents/{documentId:guid}/publish",
                PublishDocument)
            .WithName("PublishProjectDocument")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM tech-reviews (if needed) and publishes current revision to Owner.");

        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/documents/{documentId:guid}/acknowledge",
                AcknowledgeDocument)
            .WithName("AcknowledgeProjectDocument")
            .WithTags("ActiveProject-Owner")
            .WithSummary("Owner acknowledges a published document that requires acknowledgement.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/documents/{documentId:guid}/withdraw",
                WithdrawDocument)
            .WithName("WithdrawProjectDocument")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM withdraws a Published revision (payload stays; Owner projection drops).");

        app.MapDelete(
                "/v1/contractor/projects/{projectId:guid}/documents/{documentId:guid}",
                VoidDocument)
            .WithName("VoidProjectDocument")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM soft-deletes a document (lifecycle Void; forensic row retained).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/documents/{documentId:guid}/return",
                ReturnDocument)
            .WithName("ReturnProjectDocument")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM returns an internal revision to draft with reason (no ObjectKey leak).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/documents/{documentId:guid}/revisions",
                CreateDocumentRevision)
            .WithName("CreateDocumentRevision")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM creates an immutable new revision (does not auto-publish).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/documents/{documentId:guid}/tech-review",
                TechReviewDocument)
            .WithName("TechReviewDocument")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM marks current revision Reviewed (Reviewed ≠ Published).");

        app.MapGet(
                "/v1/owner/projects/{projectId:guid}/documents/{documentId:guid}/revisions",
                ListOwnerDocumentRevisions)
            .WithName("ListOwnerDocumentRevisions")
            .WithTags("ActiveProject-Owner")
            .WithSummary("Owner lists published revisions and acknowledgement status (no ObjectKeys).");

        return app;
    }

    private static async Task<IResult> ListDocuments(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        OwnerPublishedDocumentProjectionPolicy ownerPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor!, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IDocumentWorkspace>();
        if (workspace is null)
            return Unavailable();

        var items = await workspace.ListAsync(projectId, gate.Actor!, cancellationToken);

        if (gate.Actor!.Role == ActorRole.ProjectOwner)
        {
            var published = items
                .Where(i => i.CurrentRevision is not null)
                .Select(i => ownerPolicy.Project(gate.Actor, i.Document, i.CurrentRevision!))
                .Where(dto => dto is not null)
                .Select(dto => dto!)
                .ToList();
            return Results.Ok(published);
        }

        var summaries = items.Select(i => new DocumentSummaryDto(
            i.Document.Id,
            i.Document.ProjectId,
            i.Document.Title,
            i.Document.DocCode,
            i.Document.Category.ToString(),
            i.Document.CurrentRevisionLabel,
            i.Document.OwnerPublicationStatus.ToString(),
            i.Document.RequiresOwnerAcknowledgement,
            i.Document.AcknowledgedByOwnerAt)).ToList();

        return Results.Ok(summaries);
    }

    private static async Task<IResult> GetDocument(
        Guid projectId,
        Guid documentId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        OwnerPublishedDocumentProjectionPolicy ownerPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor!, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IDocumentWorkspace>();
        if (workspace is null)
            return Unavailable();

        var got = await workspace.GetAsync(projectId, documentId, gate.Actor!, cancellationToken);
        if (got is null)
            return Results.NotFound();

        var (document, revisions) = got.Value;
        var current = revisions
            .FirstOrDefault(r =>
                string.Equals(r.RevisionCode, document.CurrentRevisionLabel, StringComparison.OrdinalIgnoreCase))
            ?? revisions.OrderByDescending(r => r.CreatedAt).FirstOrDefault();

        if (gate.Actor!.Role == ActorRole.ProjectOwner)
        {
            if (current is null)
                return Results.NotFound();
            var ownerDto = ownerPolicy.Project(gate.Actor, document, current);
            return ownerDto is null ? Results.NotFound() : Results.Ok(ownerDto);
        }

        return Results.Ok(new DocumentSummaryDto(
            document.Id,
            document.ProjectId,
            document.Title,
            document.DocCode,
            document.Category.ToString(),
            document.CurrentRevisionLabel,
            document.OwnerPublicationStatus.ToString(),
            document.RequiresOwnerAcknowledgement,
            document.AcknowledgedByOwnerAt));
    }

    private static async Task<IResult> RegisterDocument(
        Guid projectId,
        DocumentRegisterRequest? request,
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
            return Forbidden("Only the Contractor PM may register documents.");

        if (request is null)
            return BadRequest("Request body is required.");

        if (!Enum.TryParse<DocumentCategory>(request.Category, ignoreCase: true, out var category))
            return BadRequest($"Unknown document category '{request.Category}'.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IDocumentWorkspace>();
        if (workspace is null)
            return Unavailable();

        var existing = await workspace.ListAsync(projectId, gate.Actor, cancellationToken);
        var docs = existing.Select(e => e.Document).ToList();
        var allRevs = new List<DocumentRevision>();
        foreach (var item in existing)
        {
            var got = await workspace.GetAsync(projectId, item.Document.Id, gate.Actor, cancellationToken);
            if (got is not null)
                allRevs.AddRange(got.Value.Revisions);
        }

        var result = DocumentService.RegisterOrRevise(
            gate.Actor,
            projectId,
            request.Title,
            request.DocCode,
            category,
            request.RevisionCode,
            request.ObjectKey,
            request.MimeType,
            request.SizeBytes,
            request.RequiresOwnerAcknowledgement,
            DateTimeOffset.UtcNow,
            docs,
            allRevs);

        if (!result.IsSuccess)
            return DocumentFailure(result.Error!);

        var registered = result.Value!;
        var revisions = registered.PriorRevisions.Append(registered.Revision).ToList();
        workspace.Save(registered.Document, revisions);

        return Results.Ok(ToReceipt(
            registered.Document,
            registered.Revision));
    }

    private static async Task<IResult> PublishDocument(
        Guid projectId,
        Guid documentId,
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
            return Forbidden("Only the Contractor PM may publish documents.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IDocumentWorkspace>();
        if (workspace is null)
            return Unavailable();

        var got = await workspace.GetAsync(projectId, documentId, gate.Actor, cancellationToken);
        if (got is null)
            return Results.NotFound();

        var (document, revisions) = got.Value;
        var current = revisions
            .OrderByDescending(r => r.CreatedAt)
            .FirstOrDefault(r =>
                string.Equals(r.RevisionCode, document.CurrentRevisionLabel, StringComparison.OrdinalIgnoreCase))
            ?? revisions.OrderByDescending(r => r.CreatedAt).FirstOrDefault();

        if (current is null)
            return Results.NotFound();

        var revision = current;
        if (revision.ReviewState is DocumentReviewState.Draft or DocumentReviewState.Submitted)
        {
            var reviewed = DocumentService.MarkReviewed(gate.Actor, document, revision);
            if (!reviewed.IsSuccess)
                return DocumentFailure(reviewed.Error!);
            revision = reviewed.Value!;
        }

        var published = DocumentService.PublishToOwner(
            gate.Actor,
            document,
            revision,
            revisions.Select(r => r.Id == revision.Id ? revision : r).ToList(),
            DateTimeOffset.UtcNow);

        if (!published.IsSuccess)
            return DocumentFailure(published.Error!);

        workspace.Save(published.Value!.Document, published.Value.AllRevisions);
        return Results.Ok(ToReceipt(published.Value.Document, published.Value.Published));
    }

    private static async Task<IResult> AcknowledgeDocument(
        Guid projectId,
        Guid documentId,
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
            return Forbidden("Only the project Owner may acknowledge documents.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IDocumentWorkspace>();
        if (workspace is null)
            return Unavailable();

        var got = await workspace.GetAsync(projectId, documentId, gate.Actor, cancellationToken);
        if (got is null)
            return Results.NotFound();

        var (document, revisions) = got.Value;
        var publishedRevision = revisions.FirstOrDefault(r =>
            r.PublicationState == DocumentPublicationState.Published &&
            string.Equals(r.RevisionCode, document.CurrentRevisionLabel, StringComparison.OrdinalIgnoreCase))
            ?? revisions.FirstOrDefault(r => r.PublicationState == DocumentPublicationState.Published);

        if (publishedRevision is null)
            return Results.NotFound();

        var ack = DocumentService.Acknowledge(
            gate.Actor, document, publishedRevision, DateTimeOffset.UtcNow);
        if (!ack.IsSuccess)
            return DocumentFailure(ack.Error!);

        var nextRevisions = revisions
            .Select(r => r.Id == ack.Value!.Revision.Id ? ack.Value.Revision : r)
            .ToList();
        workspace.Save(ack.Value!.Document, nextRevisions);
        return Results.Ok(ToReceipt(ack.Value.Document, ack.Value.Revision));
    }

    private static async Task<IResult> WithdrawDocument(
        Guid projectId,
        Guid documentId,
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
            return Forbidden("Only the Contractor PM may withdraw published documents.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IDocumentWorkspace>();
        if (workspace is null)
            return Unavailable();

        var got = await workspace.GetAsync(projectId, documentId, gate.Actor, cancellationToken);
        if (got is null)
            return Results.NotFound();

        var (document, revisions) = got.Value;
        var publishedRevision = revisions.FirstOrDefault(r =>
            r.PublicationState == DocumentPublicationState.Published &&
            string.Equals(r.RevisionCode, document.CurrentRevisionLabel, StringComparison.OrdinalIgnoreCase))
            ?? revisions.FirstOrDefault(r => r.PublicationState == DocumentPublicationState.Published);

        if (publishedRevision is null)
            return Results.NotFound();

        var withdrawn = DocumentService.Withdraw(
            gate.Actor, document, publishedRevision, DateTimeOffset.UtcNow);
        if (!withdrawn.IsSuccess)
            return DocumentFailure(withdrawn.Error!);

        var nextRevisions = revisions
            .Select(r => r.Id == withdrawn.Value!.Revision.Id ? withdrawn.Value.Revision : r)
            .ToList();
        workspace.Save(withdrawn.Value!.Document, nextRevisions);
        return Results.Ok(ToReceipt(withdrawn.Value.Document, withdrawn.Value.Revision));
    }

    private static async Task<IResult> VoidDocument(
        Guid projectId,
        Guid documentId,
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
            return Forbidden("Only the Contractor PM may void documents.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IDocumentWorkspace>();
        if (workspace is null)
            return Unavailable();

        var got = await workspace.GetAsync(projectId, documentId, gate.Actor, cancellationToken);
        if (got is null)
            return Results.NotFound();

        var (document, revisions) = got.Value;
        var voided = DocumentService.MarkVoid(gate.Actor, document, revisions, DateTimeOffset.UtcNow);
        if (!voided.IsSuccess)
            return DocumentFailure(voided.Error!);

        workspace.Save(voided.Value!.Document, voided.Value.Revisions);
        var current = voided.Value.Revisions
            .OrderByDescending(r => r.CreatedAt)
            .FirstOrDefault(r =>
                string.Equals(r.RevisionCode, voided.Value.Document.CurrentRevisionLabel, StringComparison.OrdinalIgnoreCase))
            ?? voided.Value.Revisions.OrderByDescending(r => r.CreatedAt).FirstOrDefault();

        return current is null
            ? Results.Ok(new
            {
                documentId = voided.Value.Document.Id,
                projectId = voided.Value.Document.ProjectId,
                lifecycleStatus = voided.Value.Document.Status.ToString()
            })
            : Results.Ok(ToReceipt(voided.Value.Document, current));
    }

    private static async Task<IResult> ReturnDocument(
        Guid projectId,
        Guid documentId,
        DocumentReturnRequest? request,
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
            return Forbidden("Only the Contractor PM may return document revisions.");

        if (request is null || string.IsNullOrWhiteSpace(request.ReturnReason))
            return BadRequest("returnReason is required.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IDocumentWorkspace>();
        if (workspace is null)
            return Unavailable();

        var got = await workspace.GetAsync(projectId, documentId, gate.Actor, cancellationToken);
        if (got is null)
            return Results.NotFound();

        var (document, revisions) = got.Value;
        var current = revisions
            .OrderByDescending(r => r.CreatedAt)
            .FirstOrDefault(r =>
                string.Equals(r.RevisionCode, document.CurrentRevisionLabel, StringComparison.OrdinalIgnoreCase))
            ?? revisions.OrderByDescending(r => r.CreatedAt).FirstOrDefault();

        if (current is null)
            return Results.NotFound();

        var returned = DocumentService.ReturnToDraft(
            gate.Actor, document, current, request.ReturnReason, DateTimeOffset.UtcNow);
        if (!returned.IsSuccess)
            return DocumentFailure(returned.Error!);

        var next = revisions.Select(r => r.Id == returned.Value!.Revision.Id ? returned.Value.Revision : r).ToList();
        workspace.Save(returned.Value!.Document, next);
        return Results.Ok(ToReceipt(returned.Value.Document, returned.Value.Revision));
    }

    private static async Task<IResult> CreateDocumentRevision(
        Guid projectId,
        Guid documentId,
        DocumentRevisionCreateRequest? request,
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
            return Forbidden("Only the Contractor PM may create document revisions.");

        if (request is null ||
            string.IsNullOrWhiteSpace(request.RevisionCode) ||
            string.IsNullOrWhiteSpace(request.ObjectKey) ||
            string.IsNullOrWhiteSpace(request.MimeType))
        {
            return BadRequest("revisionCode, objectKey, mimeType, and sizeBytes are required.");
        }

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IDocumentWorkspace>();
        if (workspace is null)
            return Unavailable();

        var got = await workspace.GetAsync(projectId, documentId, gate.Actor, cancellationToken);
        if (got is null)
            return Results.NotFound();

        var (document, revisions) = got.Value;
        var existing = await workspace.ListAsync(projectId, gate.Actor, cancellationToken);
        var docs = existing.Select(e => e.Document).ToList();
        var allRevs = new List<DocumentRevision>();
        foreach (var item in existing)
        {
            var row = await workspace.GetAsync(projectId, item.Document.Id, gate.Actor, cancellationToken);
            if (row is not null)
                allRevs.AddRange(row.Value.Revisions);
        }

        var result = DocumentService.RegisterOrRevise(
            gate.Actor,
            projectId,
            request.Title ?? document.Title,
            document.DocCode,
            document.Category,
            request.RevisionCode,
            request.ObjectKey,
            request.MimeType,
            request.SizeBytes,
            request.RequiresOwnerAcknowledgement ?? document.RequiresOwnerAcknowledgement,
            DateTimeOffset.UtcNow,
            docs,
            allRevs,
            documentId: document.Id);

        if (!result.IsSuccess)
            return DocumentFailure(result.Error!);

        var registered = result.Value!;
        var next = registered.PriorRevisions.Append(registered.Revision).ToList();
        workspace.Save(registered.Document, next);
        return Results.Ok(ToReceipt(registered.Document, registered.Revision));
    }

    private static async Task<IResult> TechReviewDocument(
        Guid projectId,
        Guid documentId,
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
            return Forbidden("Only the Contractor PM may tech-review documents.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IDocumentWorkspace>();
        if (workspace is null)
            return Unavailable();

        var got = await workspace.GetAsync(projectId, documentId, gate.Actor, cancellationToken);
        if (got is null)
            return Results.NotFound();

        var (document, revisions) = got.Value;
        var current = revisions
            .OrderByDescending(r => r.CreatedAt)
            .FirstOrDefault(r =>
                string.Equals(r.RevisionCode, document.CurrentRevisionLabel, StringComparison.OrdinalIgnoreCase))
            ?? revisions.OrderByDescending(r => r.CreatedAt).FirstOrDefault();

        if (current is null)
            return Results.NotFound();

        var reviewed = DocumentService.MarkReviewed(gate.Actor, document, current);
        if (!reviewed.IsSuccess)
            return DocumentFailure(reviewed.Error!);

        var next = revisions.Select(r => r.Id == reviewed.Value!.Id ? reviewed.Value! : r).ToList();
        workspace.Save(document, next);
        return Results.Ok(ToReceipt(document, reviewed.Value!));
    }

    private static async Task<IResult> ListOwnerDocumentRevisions(
        Guid projectId,
        Guid documentId,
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
            return Forbidden("Only the Project Owner may list Owner document revisions.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IDocumentWorkspace>();
        if (workspace is null)
            return Unavailable();

        var got = await workspace.GetAsync(projectId, documentId, gate.Actor, cancellationToken);
        if (got is null)
            return Results.NotFound();

        var published = got.Value.Revisions
            .Where(r => r.PublicationState == DocumentPublicationState.Published)
            .OrderBy(r => r.CreatedAt)
            .Select(r => new OwnerDocumentRevisionDto(
                r.Id,
                r.DocumentId,
                r.RevisionCode,
                r.ReviewState.ToString(),
                r.PublicationState.ToString(),
                r.PublishedAt,
                r.AcknowledgedByOwnerAt))
            .ToList();

        // Owner must never see unpublished revisions or ObjectKeys.
        if (published.Count == 0)
            return Results.NotFound();

        return Results.Ok(published);
    }

    private static DocumentMutationReceiptDto ToReceipt(
        ProjectDocument document,
        DocumentRevision revision) =>
        new(
            document.Id,
            document.ProjectId,
            revision.Id,
            document.DocCode,
            revision.RevisionCode,
            document.OwnerPublicationStatus.ToString(),
            revision.PublicationState.ToString(),
            revision.ReviewState.ToString(),
            revision.PublishedAt,
            revision.AcknowledgedByOwnerAt ?? document.AcknowledgedByOwnerAt);

    private static IResult DocumentFailure(DocumentsError error)
    {
        var status = error.Code switch
        {
            DocumentsErrorCode.ActorNotInScope => StatusCodes.Status403Forbidden,
            DocumentsErrorCode.UploadNotPublish => StatusCodes.Status409Conflict,
            DocumentsErrorCode.InvalidState => StatusCodes.Status409Conflict,
            DocumentsErrorCode.DuplicateRevision => StatusCodes.Status409Conflict,
            DocumentsErrorCode.UnpublishedRevision => StatusCodes.Status409Conflict,
            DocumentsErrorCode.AcknowledgementNotRequired => StatusCodes.Status409Conflict,
            DocumentsErrorCode.PublicUrlForbidden => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status400BadRequest
        };

        return Results.Json(
            new
            {
                title = "Document operation rejected",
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
