using System.Reflection;
using BuildZync.Contracts.Common;
using BuildZync.Contracts.Modules.Finance;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Finance;

namespace BuildZync.Application.Features.Finance;

/// <summary>
/// M6-08 Owner claim decision projections — submitted/decided claims only; no private cost leakage.
/// </summary>
public sealed class OwnerClaimProjectionPolicy
{
    public OwnerClaimDecisionDto? Project(ActorContext owner, MilestoneClaim claim)
    {
        EnsureOwnerAssigned(owner, claim.ProjectId);

        if (claim.Status is ClaimStatus.Draft or ClaimStatus.Cancelled)
            return null;

        DateTimeOffset? decidedAt = claim.Status == ClaimStatus.Approved
            ? claim.ApprovedAt
            : null;

        return new OwnerClaimDecisionDto(
            claim.Id,
            claim.ProjectId,
            claim.ClaimNumber,
            claim.Status.ToString(),
            MoneyAmountDto.Lkr(claim.TotalClaimedMinorUnits),
            claim.SubmittedAt,
            decidedAt,
            claim.RejectionReason,
            claim.ClaimVersion);
    }

    public ClaimSummaryDto ToSummary(MilestoneClaim claim) =>
        new(
            claim.Id,
            claim.ProjectId,
            claim.Status.ToString(),
            MoneyAmountDto.Lkr(claim.BaseAmountMinorUnits),
            MoneyAmountDto.Lkr(claim.VariationAmountMinorUnits),
            MoneyAmountDto.Lkr(claim.UnforeseenAmountMinorUnits));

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
        name.Contains("Wage", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Rate", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Margin", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("BankSlip", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Vault", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("InternalCost", StringComparison.OrdinalIgnoreCase);

    private static void EnsureOwnerAssigned(ActorContext actor, Guid projectId)
    {
        if (actor.Role != ActorRole.ProjectOwner)
        {
            throw new UnauthorizedAccessException(
                $"Actor role {actor.Role} cannot use Owner claim projections.");
        }

        if (!actor.IsAssignedTo(projectId))
        {
            throw new UnauthorizedAccessException(
                $"Owner '{actor.UserId}' is not assigned to project '{projectId}'.");
        }
    }
}
