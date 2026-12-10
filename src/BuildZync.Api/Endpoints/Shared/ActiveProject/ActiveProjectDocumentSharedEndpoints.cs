using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.Documents;
using BuildZync.Contracts.Modules.Documents;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Documents;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Shared Active Project document reads and document revision/receipt/error helpers.
/// </summary>
public static class ActiveProjectDocumentSharedEndpoints
{
    public static IEndpointRouteBuilder MapSharedDocumentEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/projects/{projectId:guid}/documents", ListDocuments)
            .WithName("ListProjectDocuments")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("List project documents; Owner sees published only; ObjectKey never exposed.");

        app.MapGet(
                "/v1/projects/{projectId:guid}/documents/{documentId:guid}",
                GetDocument)
            .WithName("GetProjectDocument")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Get one document; Owner sees published only; ObjectKey never exposed.");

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
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        var workspace = services.GetService<IDocumentWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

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
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        var workspace = services.GetService<IDocumentWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var got = await workspace.GetAsync(projectId, documentId, gate.Actor!, cancellationToken);
        if (got is null)
            return Results.NotFound();

        var (document, revisions) = got.Value;
        var current = FindCurrentRevision(document, revisions);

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

    internal static DocumentRevision? FindCurrentRevision(
        ProjectDocument document,
        IReadOnlyList<DocumentRevision> revisions) =>
        revisions
            .OrderByDescending(r => r.CreatedAt)
            .FirstOrDefault(r =>
                string.Equals(r.RevisionCode, document.CurrentRevisionLabel, StringComparison.OrdinalIgnoreCase))
        ?? revisions.OrderByDescending(r => r.CreatedAt).FirstOrDefault();

    internal static DocumentRevision? FindPublishedRevision(
        ProjectDocument document,
        IReadOnlyList<DocumentRevision> revisions) =>
        revisions.FirstOrDefault(r =>
            r.PublicationState == DocumentPublicationState.Published &&
            string.Equals(r.RevisionCode, document.CurrentRevisionLabel, StringComparison.OrdinalIgnoreCase))
        ?? revisions.FirstOrDefault(r => r.PublicationState == DocumentPublicationState.Published);

    internal static async Task<(List<ProjectDocument> Docs, List<DocumentRevision> AllRevisions)> LoadProjectRevisionCatalogAsync(
        IDocumentWorkspace workspace,
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        var existing = await workspace.ListAsync(projectId, actor, cancellationToken);
        var docs = existing.Select(e => e.Document).ToList();
        var allRevs = new List<DocumentRevision>();
        foreach (var item in existing)
        {
            var got = await workspace.GetAsync(projectId, item.Document.Id, actor, cancellationToken);
            if (got is not null)
                allRevs.AddRange(got.Value.Revisions);
        }

        return (docs, allRevs);
    }

    internal static DocumentMutationReceiptDto ToReceipt(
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

    internal static IResult DocumentFailure(DocumentsError error)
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

        return ActiveProjectHttpHelpers.DomainError(
            "Document operation rejected",
            status,
            error.Code.ToString(),
            error.Message);
    }
}
