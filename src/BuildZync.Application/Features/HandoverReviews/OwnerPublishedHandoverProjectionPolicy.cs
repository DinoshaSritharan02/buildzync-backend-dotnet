using System.Reflection;
using BuildZync.Contracts.Modules.HandoverReviews;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.HandoverReviews;

namespace BuildZync.Application.Features.HandoverReviews;

/// <summary>
/// M8-01 Owner published-only handover projections.
/// Unpublished drafts never appear; private document ObjectKeys are stripped.
/// </summary>
public sealed class OwnerPublishedHandoverProjectionPolicy
{
    public OwnerPublishedHandoverDto? Project(ActorContext owner, DigitalHandover package)
    {
        EnsureOwnerAssigned(owner, package.ProjectId);

        if (package.Status is HandoverStatus.Draft or HandoverStatus.ReturnedForRectification ||
            package.SubmittedAt is null)
        {
            return null;
        }

        return new OwnerPublishedHandoverDto(
            package.Id,
            package.ProjectId,
            package.Status.ToString(),
            package.PackageVersion,
            package.SubmittedAt.Value,
            package.Checklist.Where(c => c.IsCompleted).Select(c => c.Code).ToList(),
            package.CompletionFileAssetId is not null,
            package.WarrantyFileAssetId is not null,
            package.AcceptedByOwnerAt);
    }

    public HandoverPackageSummaryDto ToSummary(OwnerPublishedHandoverDto dto) =>
        new(dto.HandoverId, dto.ProjectId, dto.Status, dto.PackageVersion, PublishedToOwner: true);

    public IReadOnlyList<string> DetectPrivateFieldLeakage(Type ownerDtoType)
    {
        var leaks = new List<string>();
        foreach (var property in ownerDtoType.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (LooksLikePrivate(property.Name))
                leaks.Add(property.Name);
        }

        return leaks;
    }

    private static bool LooksLikePrivate(string name) =>
        name.Contains("ObjectKey", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("FileAsset", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Wage", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Vault", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Internal", StringComparison.OrdinalIgnoreCase);

    private static void EnsureOwnerAssigned(ActorContext actor, Guid projectId)
    {
        if (actor.Role != ActorRole.ProjectOwner)
        {
            throw new UnauthorizedAccessException(
                $"Actor role {actor.Role} cannot use Owner published handover projections.");
        }

        if (!actor.IsAssignedTo(projectId))
        {
            throw new UnauthorizedAccessException(
                $"Owner '{actor.UserId}' is not assigned to project '{projectId}'.");
        }
    }
}
