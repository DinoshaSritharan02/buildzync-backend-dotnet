using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.Documents;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Documents;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Project Owner Active Project published document acknowledgement and revision listing endpoints.
/// </summary>
public static class OwnerDocumentEndpoints
{
    public static IEndpointRouteBuilder MapOwnerDocumentEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/documents/{documentId:guid}/acknowledge",
                AcknowledgeDocument)
            .WithName("AcknowledgeProjectDocument")
            .WithTags(ActiveProjectRoleTags.Owner)
            .WithSummary("Owner acknowledges a published document that requires acknowledgement.");

        app.MapGet(
                "/v1/owner/projects/{projectId:guid}/documents/{documentId:guid}/revisions",
                ListOwnerDocumentRevisions)
            .WithName("ListOwnerDocumentRevisions")
            .WithTags(ActiveProjectRoleTags.Owner)
            .WithSummary("Owner lists published revisions and acknowledgement status (no ObjectKeys).");

        return app;
    }

    private static async Task<IResult> AcknowledgeDocument(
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

        if (gate.Actor!.Role != ActorRole.ProjectOwner)
            return ActiveProjectHttpHelpers.Forbidden("Only the project Owner may acknowledge documents.");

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

        var ack = DocumentService.Acknowledge(
            gate.Actor, document, publishedRevision, DateTimeOffset.UtcNow);
        if (!ack.IsSuccess)
            return ActiveProjectDocumentSharedEndpoints.DocumentFailure(ack.Error!);

        var nextRevisions = revisions
            .Select(r => r.Id == ack.Value!.Revision.Id ? ack.Value.Revision : r)
            .ToList();
        workspace.Save(ack.Value!.Document, nextRevisions);
        return Results.Ok(ActiveProjectDocumentSharedEndpoints.ToReceipt(
            ack.Value.Document, ack.Value.Revision));
    }

    private static async Task<IResult> ListOwnerDocumentRevisions(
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

        if (gate.Actor!.Role != ActorRole.ProjectOwner)
            return ActiveProjectHttpHelpers.Forbidden("Only the Project Owner may list Owner document revisions.");

        var workspace = services.GetService<IDocumentWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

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
}
