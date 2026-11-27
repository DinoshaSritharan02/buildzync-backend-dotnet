using System.Collections.Concurrent;
using BuildZync.Application.Abstractions;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Documents;

namespace BuildZync.Application.TestSupport;

/// <summary>Process-local document workspace for synthetic HTTP tests.</summary>
public sealed class InMemoryDocumentWorkspace : IDocumentWorkspace
{
    private readonly ConcurrentDictionary<Guid, ProjectDocument> _documents = new();
    private readonly ConcurrentDictionary<Guid, List<DocumentRevision>> _revisions = new();

    public InMemoryDocumentWorkspace()
    {
        Save(SyntheticDocumentFixture.InternalDocument, [SyntheticDocumentFixture.InternalRevision]);
        Save(SyntheticDocumentFixture.PublishedDocument, [SyntheticDocumentFixture.PublishedRevision]);
        Save(SyntheticDocumentFixture.MunicipalPermitDocument, [SyntheticDocumentFixture.MunicipalPermitRevision]);
    }

    public Task<IReadOnlyList<(ProjectDocument Document, DocumentRevision? CurrentRevision)>> ListAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
        {
            return Task.FromResult<IReadOnlyList<(ProjectDocument, DocumentRevision?)>>([]);
        }

        var list = _documents.Values
            .Where(d => d.ProjectId == projectId)
            .Select(d =>
            {
                _revisions.TryGetValue(d.Id, out var revs);
                var current = revs?
                    .OrderByDescending(r => r.PublishedAt ?? r.CreatedAt)
                    .FirstOrDefault(r =>
                        string.Equals(r.RevisionCode, d.CurrentRevisionLabel, StringComparison.OrdinalIgnoreCase))
                    ?? revs?.OrderByDescending(r => r.CreatedAt).FirstOrDefault();
                return (d, current);
            })
            .ToList();

        return Task.FromResult<IReadOnlyList<(ProjectDocument, DocumentRevision?)>>(list);
    }

    public Task<(ProjectDocument Document, IReadOnlyList<DocumentRevision> Revisions)?> GetAsync(
        Guid projectId,
        Guid documentId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<(ProjectDocument, IReadOnlyList<DocumentRevision>)?>(null);

        if (!_documents.TryGetValue(documentId, out var document) || document.ProjectId != projectId)
            return Task.FromResult<(ProjectDocument, IReadOnlyList<DocumentRevision>)?>(null);

        _revisions.TryGetValue(documentId, out var revs);
        IReadOnlyList<DocumentRevision> revisions = revs ?? [];
        return Task.FromResult<(ProjectDocument, IReadOnlyList<DocumentRevision>)?>((document, revisions));
    }

    public Task<IReadOnlyList<(ProjectDocument Document, DocumentRevision? CurrentRevision)>> ListForProjectAsync(
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var list = _documents.Values
            .Where(d => d.ProjectId == projectId)
            .Select(d =>
            {
                _revisions.TryGetValue(d.Id, out var revs);
                var current = revs?
                    .OrderByDescending(r => r.PublishedAt ?? r.CreatedAt)
                    .FirstOrDefault(r =>
                        string.Equals(r.RevisionCode, d.CurrentRevisionLabel, StringComparison.OrdinalIgnoreCase))
                    ?? revs?.OrderByDescending(r => r.CreatedAt).FirstOrDefault();
                return (d, current);
            })
            .ToList();

        return Task.FromResult<IReadOnlyList<(ProjectDocument, DocumentRevision?)>>(list);
    }

    public void Save(ProjectDocument document, IReadOnlyList<DocumentRevision> revisions)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(revisions);
        _documents[document.Id] = document;
        _revisions[document.Id] = revisions.ToList();
    }
}
