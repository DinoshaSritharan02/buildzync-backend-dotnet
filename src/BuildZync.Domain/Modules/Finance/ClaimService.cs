using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.Finance;

/// <summary>
/// M6-08 milestone/variation claim eligibility, versioning and Owner decision.
/// Only eligible amounts; no duplicate claim sources; rejection states; no in-app money transfer.
/// </summary>
public static class ClaimService
{
    private static readonly HashSet<ClaimStatus> ActiveSourceBlockingStatuses =
    [
        ClaimStatus.Draft,
        ClaimStatus.Submitted,
        ClaimStatus.OwnerReview,
        ClaimStatus.Approved,
        ClaimStatus.PartiallyPaid,
        ClaimStatus.Sent,
        ClaimStatus.PartiallyReconciled,
        ClaimStatus.Reconciled,
        ClaimStatus.Disputed
    ];

    public static FinanceResult<object> RejectInAppMoneyTransfer() =>
        FinanceResult<object>.Fail(
            FinanceErrorCode.MoneyTransferDenied,
            "BuildZync does not transfer money in-app. Claims and remittance proofs are records only.");

    public static FinanceResult<MilestoneClaim> CreateDraft(
        ActorContext pm,
        Guid projectId,
        string claimNumber,
        ClaimType claimType,
        Guid? milestoneId,
        DateTimeOffset createdAt,
        Guid? claimId = null)
    {
        var scope = ClaimActorScopePolicy.EnsureAssignedPm(pm, projectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        if (string.IsNullOrWhiteSpace(claimNumber))
        {
            return FinanceResult<MilestoneClaim>.Fail(
                FinanceErrorCode.ValidationFailed,
                "claim_number is required.");
        }

        if (claimType == ClaimType.MilestoneStage && milestoneId is null)
        {
            return FinanceResult<MilestoneClaim>.Fail(
                FinanceErrorCode.ValidationFailed,
                "milestone_id is required for MilestoneStage claims.");
        }

        var claim = new MilestoneClaim(
            claimId ?? Guid.NewGuid(),
            projectId,
            milestoneId,
            claimNumber.Trim(),
            claimType,
            BaseAmountMinorUnits: 0,
            VariationAmountMinorUnits: 0,
            UnforeseenAmountMinorUnits: 0,
            TotalClaimedMinorUnits: 0,
            ClaimStatus.Draft,
            SubmittedAt: null,
            ApprovedAt: null,
            RejectionReason: null,
            SourceReferenceId: null,
            ApprovedByOwnerUserId: null,
            ClaimVersion: 1,
            RowVersion: 1,
            createdAt,
            Lines: []);

        return FinanceResult<MilestoneClaim>.Ok(claim);
    }

    public static FinanceResult<MilestoneClaim> AddEligibleLine(
        ActorContext pm,
        MilestoneClaim claim,
        ClaimEligibilitySource source,
        IReadOnlyList<MilestoneClaim> existingProjectClaims,
        DateTimeOffset now,
        Guid? lineId = null)
    {
        var scope = ClaimActorScopePolicy.EnsureAssignedPm(pm, claim.ProjectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        if (claim.Status != ClaimStatus.Draft)
        {
            return FinanceResult<MilestoneClaim>.Fail(
                FinanceErrorCode.InvalidState,
                $"Lines can only be added to Draft claims; was {claim.Status}.");
        }

        if (!source.IsEligible || source.EligibleAmountMinorUnits <= 0)
        {
            return FinanceResult<MilestoneClaim>.Fail(
                FinanceErrorCode.IneligibleAmount,
                $"Source '{source.SourceId}' is not eligible or amount is not positive.");
        }

        if (claim.Lines.Any(l =>
                l.SourceType == source.SourceType &&
                l.SourceId == source.SourceId))
        {
            return FinanceResult<MilestoneClaim>.Fail(
                FinanceErrorCode.DuplicateClaimSource,
                $"Source '{source.SourceType}:{source.SourceId}' is already on this claim.");
        }

        var duplicate = FindDuplicateSource(source, claim.Id, existingProjectClaims);
        if (duplicate is not null)
        {
            return FinanceResult<MilestoneClaim>.Fail(
                FinanceErrorCode.DuplicateClaimSource,
                $"Source '{source.SourceType}:{source.SourceId}' is already claimed on '{duplicate.ClaimNumber}'.");
        }

        var line = new ClaimLineItem(
            lineId ?? Guid.NewGuid(),
            claim.Id,
            source.SourceType,
            source.SourceId,
            source.Description,
            source.EligibleAmountMinorUnits,
            source.Category,
            now);

        var lines = claim.Lines.Append(line).ToList();
        return FinanceResult<MilestoneClaim>.Ok(WithRecalculatedTotals(claim, lines));
    }

    public static FinanceResult<MilestoneClaim> Submit(
        ActorContext pm,
        MilestoneClaim claim,
        long expectedRowVersion,
        DateTimeOffset submittedAt)
    {
        var scope = ClaimActorScopePolicy.EnsureAssignedPm(pm, claim.ProjectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        var version = EnsureRowVersion(claim, expectedRowVersion);
        if (!version.IsSuccess)
            return Fail(version.Error!);

        if (claim.Status != ClaimStatus.Draft)
        {
            return FinanceResult<MilestoneClaim>.Fail(
                FinanceErrorCode.InvalidState,
                $"Only Draft claims can be submitted; was {claim.Status}.");
        }

        if (claim.Lines.Count == 0 || claim.TotalClaimedMinorUnits <= 0)
        {
            return FinanceResult<MilestoneClaim>.Fail(
                FinanceErrorCode.ValidationFailed,
                "Claim must include at least one eligible line with a positive total.");
        }

        var totals = ValidateTotals(claim);
        if (!totals.IsSuccess)
            return Fail(totals.Error!);

        return FinanceResult<MilestoneClaim>.Ok(claim with
        {
            Status = ClaimStatus.Submitted,
            SubmittedAt = submittedAt,
            RejectionReason = null,
            RowVersion = claim.RowVersion + 1
        });
    }

    public static FinanceResult<MilestoneClaim> BeginOwnerReview(
        ActorContext owner,
        MilestoneClaim claim,
        long expectedRowVersion)
    {
        var scope = ClaimActorScopePolicy.EnsureAssignedOwner(owner, claim.ProjectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        var version = EnsureRowVersion(claim, expectedRowVersion);
        if (!version.IsSuccess)
            return Fail(version.Error!);

        if (claim.Status is not (ClaimStatus.Submitted or ClaimStatus.OwnerReview))
        {
            return FinanceResult<MilestoneClaim>.Fail(
                FinanceErrorCode.InvalidState,
                $"Owner review requires Submitted claim; was {claim.Status}.");
        }

        if (claim.Status == ClaimStatus.OwnerReview)
            return FinanceResult<MilestoneClaim>.Ok(claim);

        return FinanceResult<MilestoneClaim>.Ok(claim with
        {
            Status = ClaimStatus.OwnerReview,
            RowVersion = claim.RowVersion + 1
        });
    }

    public static FinanceResult<MilestoneClaim> Approve(
        ActorContext owner,
        MilestoneClaim claim,
        long expectedRowVersion,
        DateTimeOffset approvedAt)
    {
        var scope = ClaimActorScopePolicy.EnsureAssignedOwner(owner, claim.ProjectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        var version = EnsureRowVersion(claim, expectedRowVersion);
        if (!version.IsSuccess)
            return Fail(version.Error!);

        if (claim.Status is not (ClaimStatus.Submitted or ClaimStatus.OwnerReview))
        {
            return FinanceResult<MilestoneClaim>.Fail(
                FinanceErrorCode.InvalidState,
                $"Owner can approve only Submitted/OwnerReview claims; was {claim.Status}.");
        }

        return FinanceResult<MilestoneClaim>.Ok(claim with
        {
            Status = ClaimStatus.Approved,
            ApprovedAt = approvedAt,
            ApprovedByOwnerUserId = owner.UserId,
            RejectionReason = null,
            RowVersion = claim.RowVersion + 1
        });
    }

    public static FinanceResult<MilestoneClaim> Reject(
        ActorContext owner,
        MilestoneClaim claim,
        string rejectionReason,
        long expectedRowVersion,
        DateTimeOffset rejectedAt)
    {
        var scope = ClaimActorScopePolicy.EnsureAssignedOwner(owner, claim.ProjectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        var version = EnsureRowVersion(claim, expectedRowVersion);
        if (!version.IsSuccess)
            return Fail(version.Error!);

        if (claim.Status is not (ClaimStatus.Submitted or ClaimStatus.OwnerReview))
        {
            return FinanceResult<MilestoneClaim>.Fail(
                FinanceErrorCode.InvalidState,
                $"Owner can reject only Submitted/OwnerReview claims; was {claim.Status}.");
        }

        if (string.IsNullOrWhiteSpace(rejectionReason))
        {
            return FinanceResult<MilestoneClaim>.Fail(
                FinanceErrorCode.RejectionReasonRequired,
                "rejection_reason is mandatory when rejecting a claim.");
        }

        _ = rejectedAt; // decision timestamp retained via row_version bump; ApprovedAt stays null

        return FinanceResult<MilestoneClaim>.Ok(claim with
        {
            Status = ClaimStatus.Rejected,
            RejectionReason = rejectionReason.Trim(),
            ApprovedAt = null,
            ApprovedByOwnerUserId = null,
            RowVersion = claim.RowVersion + 1
        });
    }

    /// <summary>
    /// After rejection, PM opens a new claim version (immutable prior claim retained).
    /// Rejected claim sources become free again for the new version.
    /// </summary>
    public static FinanceResult<MilestoneClaim> OpenRevisionAfterRejection(
        ActorContext pm,
        MilestoneClaim rejectedClaim,
        string newClaimNumber,
        DateTimeOffset createdAt,
        Guid? newClaimId = null)
    {
        var scope = ClaimActorScopePolicy.EnsureAssignedPm(pm, rejectedClaim.ProjectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        if (rejectedClaim.Status != ClaimStatus.Rejected)
        {
            return FinanceResult<MilestoneClaim>.Fail(
                FinanceErrorCode.InvalidState,
                $"Revision requires Rejected claim; was {rejectedClaim.Status}.");
        }

        if (string.IsNullOrWhiteSpace(newClaimNumber))
        {
            return FinanceResult<MilestoneClaim>.Fail(
                FinanceErrorCode.ValidationFailed,
                "claim_number is required for the revised claim.");
        }

        var revised = rejectedClaim with
        {
            Id = newClaimId ?? Guid.NewGuid(),
            ClaimNumber = newClaimNumber.Trim(),
            Status = ClaimStatus.Draft,
            SubmittedAt = null,
            ApprovedAt = null,
            RejectionReason = null,
            ApprovedByOwnerUserId = null,
            ClaimVersion = rejectedClaim.ClaimVersion + 1,
            RowVersion = 1,
            CreatedAt = createdAt,
            Lines = []
        };

        return FinanceResult<MilestoneClaim>.Ok(revised);
    }

    public static FinanceResult<MilestoneClaim> ValidateTotals(MilestoneClaim claim)
    {
        var baseSum = claim.Lines.Where(l => l.Category == ClaimLineCategory.Base).Sum(l => l.AmountMinorUnits);
        var variationSum = claim.Lines.Where(l => l.Category == ClaimLineCategory.Variation).Sum(l => l.AmountMinorUnits);
        var unforeseenSum = claim.Lines.Where(l => l.Category == ClaimLineCategory.Unforeseen).Sum(l => l.AmountMinorUnits);
        // Advance/Salary roll into total but not the three header buckets
        var otherSum = claim.Lines
            .Where(l => l.Category is ClaimLineCategory.Advance or ClaimLineCategory.Salary)
            .Sum(l => l.AmountMinorUnits);

        var expectedTotal = baseSum + variationSum + unforeseenSum + otherSum;

        if (baseSum != claim.BaseAmountMinorUnits ||
            variationSum != claim.VariationAmountMinorUnits ||
            unforeseenSum != claim.UnforeseenAmountMinorUnits ||
            expectedTotal != claim.TotalClaimedMinorUnits)
        {
            return FinanceResult<MilestoneClaim>.Fail(
                FinanceErrorCode.TotalsMismatch,
                "Claim line amounts do not match header totals.");
        }

        return FinanceResult<MilestoneClaim>.Ok(claim);
    }

    private static MilestoneClaim WithRecalculatedTotals(
        MilestoneClaim claim,
        IReadOnlyList<ClaimLineItem> lines)
    {
        var baseSum = lines.Where(l => l.Category == ClaimLineCategory.Base).Sum(l => l.AmountMinorUnits);
        var variationSum = lines.Where(l => l.Category == ClaimLineCategory.Variation).Sum(l => l.AmountMinorUnits);
        var unforeseenSum = lines.Where(l => l.Category == ClaimLineCategory.Unforeseen).Sum(l => l.AmountMinorUnits);
        var otherSum = lines
            .Where(l => l.Category is ClaimLineCategory.Advance or ClaimLineCategory.Salary)
            .Sum(l => l.AmountMinorUnits);

        return claim with
        {
            Lines = lines,
            BaseAmountMinorUnits = baseSum,
            VariationAmountMinorUnits = variationSum,
            UnforeseenAmountMinorUnits = unforeseenSum,
            TotalClaimedMinorUnits = baseSum + variationSum + unforeseenSum + otherSum,
            RowVersion = claim.RowVersion + 1
        };
    }

    private static MilestoneClaim? FindDuplicateSource(
        ClaimEligibilitySource source,
        Guid currentClaimId,
        IReadOnlyList<MilestoneClaim> existingProjectClaims)
    {
        foreach (var other in existingProjectClaims.Where(c =>
                     c.Id != currentClaimId && ActiveSourceBlockingStatuses.Contains(c.Status)))
        {
            if (other.Lines.Any(l =>
                    l.SourceType == source.SourceType &&
                    l.SourceId == source.SourceId))
            {
                return other;
            }
        }

        return null;
    }

    private static FinanceResult<MilestoneClaim> EnsureRowVersion(MilestoneClaim claim, long expectedRowVersion)
    {
        if (expectedRowVersion != claim.RowVersion)
        {
            return FinanceResult<MilestoneClaim>.Fail(
                FinanceErrorCode.StaleVersion,
                $"Stale claim version: expected row_version {expectedRowVersion}, actual {claim.RowVersion}.");
        }

        return FinanceResult<MilestoneClaim>.Ok(claim);
    }

    private static FinanceResult<MilestoneClaim> Fail(FinanceError error) =>
        FinanceResult<MilestoneClaim>.Fail(error.Code, error.Message);
}
