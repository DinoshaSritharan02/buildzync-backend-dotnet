using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Documents;

namespace BuildZync.Application.Abstractions;

/// <summary>Document + revision workspace for Active Project HTTP.</summary>
public interface IDocumentWorkspace
{
    Task<IReadOnlyList<(ProjectDocument Document, DocumentRevision? CurrentRevision)>> ListAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    Task<(ProjectDocument Document, IReadOnlyList<DocumentRevision> Revisions)?> GetAsync(
        Guid projectId,
        Guid documentId,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    /// <summary>Admin/governance list for a project (assignment gate not required).</summary>
    Task<IReadOnlyList<(ProjectDocument Document, DocumentRevision? CurrentRevision)>> ListForProjectAsync(
        Guid projectId,
        CancellationToken cancellationToken = default);

    void Save(ProjectDocument document, IReadOnlyList<DocumentRevision> revisions);
}
