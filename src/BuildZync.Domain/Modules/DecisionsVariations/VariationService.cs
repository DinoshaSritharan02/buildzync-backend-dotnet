using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.DecisionsVariations;

/// <summary>
/// M6-12 formal variation: draft → PM proposal → exact-version Owner decision → once-only baseline apply.
/// </summary>
public static class VariationService
{
    public static DecisionsVariationsResult<VariationRequest> CreateDraft(
        ActorContext actor,
        Guid projectId,
        string requestCode,
        string title,
        string description,
        long costImpactMinorUnits,
        int timeImpactDays,
        DateTimeOffset createdAt,
        IReadOnlyList<VariationLineItem>? lines = null,
        Guid? variationId = null)
    {
        var initiator = ResolveInitiator(actor, projectId);
        if (!initiator.IsSuccess)
            return Fail(initiator.Error!);

        if (string.IsNullOrWhiteSpace(requestCode) || string.IsNullOrWhiteSpace(title) ||
            string.IsNullOrWhiteSpace(description))
        {
            return DecisionsVariationsResult<VariationRequest>.Fail(
                DecisionsVariationsErrorCode.ValidationFailed,
                "request_code, title and description are required.");
        }

        var lineList = lines ?? [];
        var variation = new VariationRequest(
            variationId ?? Guid.NewGuid(),
            projectId,
            requestCode.Trim(),
            title.Trim(),
            description.Trim(),
            costImpactMinorUnits,
            timeImpactDays,
            initiator.Value!.Role,
            actor.UserId,
            VariationStatus.Draft,
            VariationPartyDecision.Pending,
            VariationPartyDecision.Pending,
            AppliedToContract: false,
            ApprovedAt: null,
            DecidedByOwnerUserId: null,
            RejectionReason: null,
            ProposalVersion: 0,
            RowVersion: 1,
            createdAt,
            lineList);

        return DecisionsVariationsResult<VariationRequest>.Ok(variation);
    }

    /// <summary>PM proposes the current draft to Owner (exact version locked for decision).</summary>
    public static DecisionsVariationsResult<VariationRequest> ProposeToOwner(
        ActorContext pm,
        VariationRequest variation,
        long expectedRowVersion,
        DateTimeOffset proposedAt)
    {
        var scope = VariationActorScopePolicy.EnsureAssignedPm(pm, variation.ProjectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        var version = EnsureRowVersion(variation, expectedRowVersion);
        if (!version.IsSuccess)
            return Fail(version.Error!);

        if (variation.Status != VariationStatus.Draft)
        {
            return DecisionsVariationsResult<VariationRequest>.Fail(
                DecisionsVariationsErrorCode.InvalidState,
                $"Only Draft variations can be proposed; was {variation.Status}.");
        }

        _ = proposedAt;

        return DecisionsVariationsResult<VariationRequest>.Ok(variation with
        {
            Status = VariationStatus.PendingReview,
            ContractorApprovalStatus = VariationPartyDecision.Approved,
            OwnerApprovalStatus = VariationPartyDecision.Pending,
            ProposalVersion = variation.ProposalVersion + 1,
            RejectionReason = null,
            RowVersion = variation.RowVersion + 1
        });
    }

    public static DecisionsVariationsResult<VariationRequest> OwnerApprove(
        ActorContext owner,
        VariationRequest variation,
        int expectedProposalVersion,
        long expectedRowVersion,
        DateTimeOffset approvedAt)
    {
        var scope = VariationActorScopePolicy.EnsureAssignedOwner(owner, variation.ProjectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        var version = EnsureRowVersion(variation, expectedRowVersion);
        if (!version.IsSuccess)
            return Fail(version.Error!);

        if (variation.Status != VariationStatus.PendingReview)
        {
            return DecisionsVariationsResult<VariationRequest>.Fail(
                DecisionsVariationsErrorCode.InvalidState,
                $"Owner can approve only PendingReview variations; was {variation.Status}.");
        }

        if (expectedProposalVersion != variation.ProposalVersion)
        {
            return DecisionsVariationsResult<VariationRequest>.Fail(
                DecisionsVariationsErrorCode.StaleVersion,
                $"Exact-version decision required: expected proposal_version {expectedProposalVersion}, actual {variation.ProposalVersion}.");
        }

        return DecisionsVariationsResult<VariationRequest>.Ok(variation with
        {
            Status = VariationStatus.Approved,
            OwnerApprovalStatus = VariationPartyDecision.Approved,
            ApprovedAt = approvedAt,
            DecidedByOwnerUserId = owner.UserId,
            RejectionReason = null,
            RowVersion = variation.RowVersion + 1
        });
    }

    public static DecisionsVariationsResult<VariationRequest> OwnerReject(
        ActorContext owner,
        VariationRequest variation,
        int expectedProposalVersion,
        string rejectionReason,
        long expectedRowVersion,
        DateTimeOffset rejectedAt)
    {
        var scope = VariationActorScopePolicy.EnsureAssignedOwner(owner, variation.ProjectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        var version = EnsureRowVersion(variation, expectedRowVersion);
        if (!version.IsSuccess)
            return Fail(version.Error!);

        if (variation.Status != VariationStatus.PendingReview)
        {
            return DecisionsVariationsResult<VariationRequest>.Fail(
                DecisionsVariationsErrorCode.InvalidState,
                $"Owner can reject only PendingReview variations; was {variation.Status}.");
        }

        if (expectedProposalVersion != variation.ProposalVersion)
        {
            return DecisionsVariationsResult<VariationRequest>.Fail(
                DecisionsVariationsErrorCode.StaleVersion,
                $"Exact-version decision required: expected proposal_version {expectedProposalVersion}, actual {variation.ProposalVersion}.");
        }

        if (string.IsNullOrWhiteSpace(rejectionReason))
        {
            return DecisionsVariationsResult<VariationRequest>.Fail(
                DecisionsVariationsErrorCode.RejectionReasonRequired,
                "rejection_reason is mandatory when rejecting a variation.");
        }

        _ = rejectedAt;

        return DecisionsVariationsResult<VariationRequest>.Ok(variation with
        {
            Status = VariationStatus.Rejected,
            OwnerApprovalStatus = VariationPartyDecision.Rejected,
            RejectionReason = rejectionReason.Trim(),
            ApprovedAt = null,
            DecidedByOwnerUserId = owner.UserId,
            RowVersion = variation.RowVersion + 1
        });
    }

    /// <summary>
    /// Once-only baseline application after Owner approval.
    /// Duplicate post for the same variation source is rejected.
    /// </summary>
    public static DecisionsVariationsResult<VariationBaselineApplyResult> ApplyToBaseline(
        ActorContext pm,
        VariationRequest variation,
        Guid agreementId,
        long currentContractValueMinorUnits,
        IReadOnlyList<ContractAdjustmentEntry> existingAdjustments,
        long expectedRowVersion,
        DateTimeOffset postedAt,
        Guid? adjustmentId = null)
    {
        var scope = VariationActorScopePolicy.EnsureAssignedPm(pm, variation.ProjectId);
        if (!scope.IsSuccess)
        {
            return DecisionsVariationsResult<VariationBaselineApplyResult>.Fail(
                scope.Error!.Code, scope.Error.Message);
        }

        var version = EnsureRowVersion(variation, expectedRowVersion);
        if (!version.IsSuccess)
        {
            return DecisionsVariationsResult<VariationBaselineApplyResult>.Fail(
                version.Error!.Code, version.Error.Message);
        }

        if (variation.Status != VariationStatus.Approved ||
            variation.OwnerApprovalStatus != VariationPartyDecision.Approved)
        {
            return DecisionsVariationsResult<VariationBaselineApplyResult>.Fail(
                DecisionsVariationsErrorCode.InvalidState,
                "Baseline apply requires an Owner-approved variation.");
        }

        if (variation.AppliedToContract)
        {
            return DecisionsVariationsResult<VariationBaselineApplyResult>.Fail(
                DecisionsVariationsErrorCode.DuplicateBaselinePost,
                $"Variation '{variation.RequestCode}' was already applied to the contract baseline.");
        }

        if (existingAdjustments.Any(a =>
                a.ProjectId == variation.ProjectId &&
                a.SourceType == ContractAdjustmentSourceType.Variation &&
                a.SourceId == variation.Id))
        {
            return DecisionsVariationsResult<VariationBaselineApplyResult>.Fail(
                DecisionsVariationsErrorCode.DuplicateBaselinePost,
                $"contract_adjustment already exists for variation '{variation.Id}'.");
        }

        var entry = new ContractAdjustmentEntry(
            adjustmentId ?? Guid.NewGuid(),
            variation.ProjectId,
            agreementId,
            ContractAdjustmentSourceType.Variation,
            variation.Id,
            variation.CostImpactMinorUnits,
            pm.UserId,
            variation.DecidedByOwnerUserId,
            ReversesEntryId: null,
            postedAt);

        var nextVariation = variation with
        {
            AppliedToContract = true,
            RowVersion = variation.RowVersion + 1
        };

        return DecisionsVariationsResult<VariationBaselineApplyResult>.Ok(
            new VariationBaselineApplyResult(
                nextVariation,
                entry,
                currentContractValueMinorUnits,
                currentContractValueMinorUnits + variation.CostImpactMinorUnits));
    }

    private static DecisionsVariationsResult<(VariationInitiatorRole Role, Guid UserId)> ResolveInitiator(
        ActorContext actor,
        Guid projectId)
    {
        if (actor.Role == ActorRole.ContractorPm)
        {
            var pm = VariationActorScopePolicy.EnsureAssignedPm(actor, projectId);
            if (!pm.IsSuccess)
                return DecisionsVariationsResult<(VariationInitiatorRole, Guid)>.Fail(
                    pm.Error!.Code, pm.Error.Message);

            return DecisionsVariationsResult<(VariationInitiatorRole, Guid)>.Ok(
                (VariationInitiatorRole.ContractorPm, actor.UserId));
        }

        if (actor.Role == ActorRole.ProjectOwner)
        {
            var owner = VariationActorScopePolicy.EnsureAssignedOwner(actor, projectId);
            if (!owner.IsSuccess)
                return DecisionsVariationsResult<(VariationInitiatorRole, Guid)>.Fail(
                    owner.Error!.Code, owner.Error.Message);

            return DecisionsVariationsResult<(VariationInitiatorRole, Guid)>.Ok(
                (VariationInitiatorRole.ProjectOwner, actor.UserId));
        }

        return DecisionsVariationsResult<(VariationInitiatorRole, Guid)>.Fail(
            DecisionsVariationsErrorCode.ActorNotInScope,
            $"Role {actor.Role} cannot create variation drafts.");
    }

    private static DecisionsVariationsResult<VariationRequest> EnsureRowVersion(
        VariationRequest variation,
        long expectedRowVersion)
    {
        if (expectedRowVersion != variation.RowVersion)
        {
            return DecisionsVariationsResult<VariationRequest>.Fail(
                DecisionsVariationsErrorCode.StaleVersion,
                $"Stale variation version: expected row_version {expectedRowVersion}, actual {variation.RowVersion}.");
        }

        return DecisionsVariationsResult<VariationRequest>.Ok(variation);
    }

    private static DecisionsVariationsResult<VariationRequest> Fail(DecisionsVariationsError error) =>
        DecisionsVariationsResult<VariationRequest>.Fail(error.Code, error.Message);
}
