using System.Reflection;
using BuildZync.Contracts.Modules.Documents;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Documents;

namespace BuildZync.Application.Features.Documents;

/// <summary>
/// M6-05 Owner published-only document projections.
/// Unpublished / withdrawn revisions never appear; private object keys are stripped.
/// </summary>
public sealed class OwnerPublishedDocumentProjectionPolicy
{
    public OwnerPublishedDocumentDto? Project(
        ActorContext owner,
        ProjectDocument document,
        DocumentRevision revision)
    {
        EnsureOwnerAssigned(owner, document.ProjectId);

        if (document.OwnerPublicationStatus != OwnerPublicationStatus.Published ||
            revision.PublicationState != DocumentPublicationState.Published ||
            revision.PublishedAt is null)
        {
            return null;
        }

        return new OwnerPublishedDocumentDto(
            document.Id,
            document.ProjectId,
            revision.Id,
            document.Title,
            document.DocCode,
            document.Category.ToString(),
            revision.RevisionCode,
            revision.PublishedAt.Value,
            document.RequiresOwnerAcknowledgement,
            revision.AcknowledgedByOwnerAt ?? document.AcknowledgedByOwnerAt);
    }

    public IReadOnlyList<OwnerPublishedDocumentDto> ProjectList(
        ActorContext owner,
        IEnumerable<(ProjectDocument Document, DocumentRevision Revision)> sources) =>
        sources
            .Select(s => Project(owner, s.Document, s.Revision))
            .Where(dto => dto is not null)
            .Select(dto => dto!)
            .ToList();

    public DocumentRevisionSummaryDto ToSummary(OwnerPublishedDocumentDto dto) =>
        new(dto.DocumentId, dto.ProjectId, dto.Title, dto.RevisionLabel, PublishedToOwner: true);

    public IReadOnlyList<string> DetectPrivateFieldLeakage(Type ownerDtoType)
    {
        var leaks = new List<string>();
        foreach (var property in ownerDtoType.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (LooksLikeInternal(property.Name))
                leaks.Add(property.Name);
        }

        return leaks;
    }

    private static bool LooksLikeInternal(string name) =>
        name.Contains("ObjectKey", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Wage", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Rate", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Cost", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Internal", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("FileAsset", StringComparison.OrdinalIgnoreCase);

    private static void EnsureOwnerAssigned(ActorContext actor, Guid projectId)
    {
        if (actor.Role != ActorRole.ProjectOwner)
        {
            throw new UnauthorizedAccessException(
                $"Actor role {actor.Role} cannot use Owner published document projections.");
        }

        if (!actor.IsAssignedTo(projectId))
        {
            throw new UnauthorizedAccessException(
                $"Owner '{actor.UserId}' is not assigned to project '{projectId}'.");
        }
    }
}
