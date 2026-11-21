namespace BuildZync.Domain.Modules.Documents;

/// <summary>Outcome of upload/register — document header + new revision (Upload ≠ Publish).</summary>
public sealed record DocumentRegisterResult(
    ProjectDocument Document,
    DocumentRevision Revision,
    IReadOnlyList<DocumentRevision> PriorRevisions);
