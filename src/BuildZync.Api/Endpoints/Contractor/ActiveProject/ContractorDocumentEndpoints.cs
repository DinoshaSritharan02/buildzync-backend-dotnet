using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.Documents;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Documents;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Contractor PM Active Project document registration, revision, tech-review, publication, and lifecycle endpoints.
/// </summary>
public static class ContractorDocumentEndpoints
{
    public static IEndpointRouteBuilder MapContractorDocumentEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost("/v1/contractor/projects/{projectId:guid}/documents", RegisterDocument)
            .WithName("RegisterProjectDocument")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM registers/revises a document revision (does not publish).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/documents/{documentId:guid}/publish",
                PublishDocument)
            .WithName("PublishProjectDocument")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM tech-reviews (if needed) and publishes current revision to Owner.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/documents/{documentId:guid}/withdraw",
                WithdrawDocument)
            .WithName("WithdrawProjectDocument")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM withdraws a Published revision (payload stays; Owner projection drops).");

        app.MapDelete(
                "/v1/contractor/projects/{projectId:guid}/documents/{documentId:guid}",
                VoidDocument)
            .WithName("VoidProjectDocument")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM soft-deletes a document (lifecycle Void; forensic row retained).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/documents/{documentId:guid}/return",
                ReturnDocument)
            .WithName("ReturnProjectDocument")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM returns an internal revision to draft with reason (no ObjectKey leak).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/documents/{documentId:guid}/revisions",
                CreateDocumentRevision)
            .WithName("CreateDocumentRevision")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM creates an immutable new revision (does not auto-publish).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/documents/{documentId:guid}/tech-review",
                TechReviewDocument)
            .WithName("TechReviewDocument")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM marks current revision Reviewed (Reviewed ≠ Published).");

        return app;
    }

    private static async Task<IResult> RegisterDocument(
        Guid projectId,
        DocumentRegisterRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may register documents.");

        if (request is null)
            return ActiveProjectHttpHelpers.BadRequest("Request body is required.");

        if (!Enum.TryParse<DocumentCategory>(request.Category, ignoreCase: true, out var category))
            return ActiveProjectHttpHelpers.BadRequest($"Unknown document category '{request.Category}'.");

        var workspace = services.GetService<IDocumentWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var (docs, allRevs) = await ActiveProjectDocumentSharedEndpoints.LoadProjectRevisionCatalogAsync(
            workspace, projectId, gate.Actor, cancellationToken);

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
            return ActiveProjectDocumentSharedEndpoints.DocumentFailure(result.Error!);

        var registered = result.Value!;
        var revisions = registered.PriorRevisions.Append(registered.Revision).ToList();
        workspace.Save(registered.Document, revisions);

        return Results.Ok(ActiveProjectDocumentSharedEndpoints.ToReceipt(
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
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may publish documents.");

        var workspace = services.GetService<IDocumentWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var got = await workspace.GetAsync(projectId, documentId, gate.Actor, cancellationToken);
        if (got is null)
            return Results.NotFound();

        var (document, revisions) = got.Value;
        var current = ActiveProjectDocumentSharedEndpoints.FindCurrentRevision(document, revisions);
        if (current is null)
            return Results.NotFound();

        var revision = current;
        if (revision.ReviewState is DocumentReviewState.Draft or DocumentReviewState.Submitted)
        {
            var reviewed = DocumentService.MarkReviewed(gate.Actor, document, revision);
            if (!reviewed.IsSuccess)
                return ActiveProjectDocumentSharedEndpoints.DocumentFailure(reviewed.Error!);
            revision = reviewed.Value!;
        }

        var published = DocumentService.PublishToOwner(
            gate.Actor,
            document,
            revision,
            revisions.Select(r => r.Id == revision.Id ? revision : r).ToList(),
            DateTimeOffset.UtcNow);

        if (!published.IsSuccess)
            return ActiveProjectDocumentSharedEndpoints.DocumentFailure(published.Error!);

        workspace.Save(published.Value!.Document, published.Value.AllRevisions);
        return Results.Ok(ActiveProjectDocumentSharedEndpoints.ToReceipt(
            published.Value.Document, published.Value.Published));
    }

    private static async Task<IResult> WithdrawDocument(
        Guid projectId,
        Guid documentId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may withdraw published documents.");

        var workspace = services.GetService<IDocumentWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var got = await workspace.GetAsync(projectId, documentId, gate.Actor, cancellationToken);
        if (got is null)
            return Results.NotFound();

        var (document, revisions) = got.Value;
        var publishedRevision = ActiveProjectDocumentSharedEndpoints.FindPublishedRevision(document, revisions);
        if (publishedRevision is null)
            return Results.NotFound();

        var withdrawn = DocumentService.Withdraw(
            gate.Actor, document, publishedRevision, DateTimeOffset.UtcNow);
        if (!withdrawn.IsSuccess)
            return ActiveProjectDocumentSharedEndpoints.DocumentFailure(withdrawn.Error!);

        var nextRevisions = revisions
            .Select(r => r.Id == withdrawn.Value!.Revision.Id ? withdrawn.Value.Revision : r)
            .ToList();
        workspace.Save(withdrawn.Value!.Document, nextRevisions);
        return Results.Ok(ActiveProjectDocumentSharedEndpoints.ToReceipt(
            withdrawn.Value.Document, withdrawn.Value.Revision));
    }

    private static async Task<IResult> VoidDocument(
        Guid projectId,
        Guid documentId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may void documents.");

        var workspace = services.GetService<IDocumentWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var got = await workspace.GetAsync(projectId, documentId, gate.Actor, cancellationToken);
        if (got is null)
            return Results.NotFound();

        var (document, revisions) = got.Value;
        var voided = DocumentService.MarkVoid(gate.Actor, document, revisions, DateTimeOffset.UtcNow);
        if (!voided.IsSuccess)
            return ActiveProjectDocumentSharedEndpoints.DocumentFailure(voided.Error!);

        workspace.Save(voided.Value!.Document, voided.Value.Revisions);
        var current = ActiveProjectDocumentSharedEndpoints.FindCurrentRevision(
            voided.Value.Document, voided.Value.Revisions);

        return current is null
            ? Results.Ok(new
            {
                documentId = voided.Value.Document.Id,
                projectId = voided.Value.Document.ProjectId,
                lifecycleStatus = voided.Value.Document.Status.ToString()
            })
            : Results.Ok(ActiveProjectDocumentSharedEndpoints.ToReceipt(voided.Value.Document, current));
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
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may return document revisions.");

        if (request is null || string.IsNullOrWhiteSpace(request.ReturnReason))
            return ActiveProjectHttpHelpers.BadRequest("returnReason is required.");

        var workspace = services.GetService<IDocumentWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var got = await workspace.GetAsync(projectId, documentId, gate.Actor, cancellationToken);
        if (got is null)
            return Results.NotFound();

        var (document, revisions) = got.Value;
        var current = ActiveProjectDocumentSharedEndpoints.FindCurrentRevision(document, revisions);
        if (current is null)
            return Results.NotFound();

        var returned = DocumentService.ReturnToDraft(
            gate.Actor, document, current, request.ReturnReason, DateTimeOffset.UtcNow);
        if (!returned.IsSuccess)
            return ActiveProjectDocumentSharedEndpoints.DocumentFailure(returned.Error!);

        var next = revisions.Select(r => r.Id == returned.Value!.Revision.Id ? returned.Value.Revision : r).ToList();
        workspace.Save(returned.Value!.Document, next);
        return Results.Ok(ActiveProjectDocumentSharedEndpoints.ToReceipt(
            returned.Value.Document, returned.Value.Revision));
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
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may create document revisions.");

        if (request is null ||
            string.IsNullOrWhiteSpace(request.RevisionCode) ||
            string.IsNullOrWhiteSpace(request.ObjectKey) ||
            string.IsNullOrWhiteSpace(request.MimeType))
        {
            return ActiveProjectHttpHelpers.BadRequest("revisionCode, objectKey, mimeType, and sizeBytes are required.");
        }

        var workspace = services.GetService<IDocumentWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var got = await workspace.GetAsync(projectId, documentId, gate.Actor, cancellationToken);
        if (got is null)
            return Results.NotFound();

        var document = got.Value.Document;
        var (docs, allRevs) = await ActiveProjectDocumentSharedEndpoints.LoadProjectRevisionCatalogAsync(
            workspace, projectId, gate.Actor, cancellationToken);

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
            return ActiveProjectDocumentSharedEndpoints.DocumentFailure(result.Error!);

        var registered = result.Value!;
        var next = registered.PriorRevisions.Append(registered.Revision).ToList();
        workspace.Save(registered.Document, next);
        return Results.Ok(ActiveProjectDocumentSharedEndpoints.ToReceipt(
            registered.Document, registered.Revision));
    }

    private static async Task<IResult> TechReviewDocument(
        Guid projectId,
        Guid documentId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may tech-review documents.");

        var workspace = services.GetService<IDocumentWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var got = await workspace.GetAsync(projectId, documentId, gate.Actor, cancellationToken);
        if (got is null)
            return Results.NotFound();

        var (document, revisions) = got.Value;
        var current = ActiveProjectDocumentSharedEndpoints.FindCurrentRevision(document, revisions);
        if (current is null)
            return Results.NotFound();

        var reviewed = DocumentService.MarkReviewed(gate.Actor, document, current);
        if (!reviewed.IsSuccess)
            return ActiveProjectDocumentSharedEndpoints.DocumentFailure(reviewed.Error!);

        var next = revisions.Select(r => r.Id == reviewed.Value!.Id ? reviewed.Value! : r).ToList();
        workspace.Save(document, next);
        return Results.Ok(ActiveProjectDocumentSharedEndpoints.ToReceipt(document, reviewed.Value!));
    }
}
