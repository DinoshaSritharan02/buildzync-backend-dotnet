using BuildZync.Domain.Modules.Shared;

namespace BuildZync.Domain.Modules.Finance;

public sealed record ClaimReconciliationSummary(
    Guid ClaimId,
    Guid ProjectId,
    string Currency,
    long ApprovedClaimTotalMinorUnits,
    long ActiveProofTotalMinorUnits,
    long VerifiedReceivedTotalMinorUnits,
    long AllocatedTotalMinorUnits,
    long RemainingToReceiveMinorUnits,
    bool HasPendingProofs,
    bool IsFullyAllocated,
    bool IsBalanced);

/// <summary>
/// Offline deterministic LKR minor-unit reconciliation calculator enforcing tenant/project
/// isolation, checked overflow arithmetic, currency lock (LKR), and proof != receipt invariants (M6-21).
/// </summary>
public static class FinanceReconciliationCalculator
{
    public const string CanonicalCurrency = "LKR";

    public static FinanceResult<ClaimReconciliationSummary> SummarizeClaim(
        MilestoneClaim claim,
        IReadOnlyList<ExternalPaymentRecord> proofs,
        IReadOnlyList<PaymentAllocation> allocations,
        string? currency = CanonicalCurrency)
    {
        ArgumentNullException.ThrowIfNull(claim);
        ArgumentNullException.ThrowIfNull(proofs);
        ArgumentNullException.ThrowIfNull(allocations);

        if (!string.Equals(currency, CanonicalCurrency, StringComparison.Ordinal))
        {
            return FinanceResult<ClaimReconciliationSummary>.Fail(
                FinanceErrorCode.ValidationFailed,
                $"Only canonical currency '{CanonicalCurrency}' is supported; got '{currency}'.");
        }

        if (claim.TotalClaimedMinorUnits < 0)
        {
            return FinanceResult<ClaimReconciliationSummary>.Fail(
                FinanceErrorCode.ValidationFailed,
                "Claim total cannot be negative.");
        }

        if (proofs.Any(p => p.ProjectId != claim.ProjectId || p.ClaimId != claim.Id))
        {
            return FinanceResult<ClaimReconciliationSummary>.Fail(
                FinanceErrorCode.ValidationFailed,
                "Cross-project or cross-claim payment proofs cannot be reconciled.");
        }

        if (allocations.Any(a => a.ClaimId != claim.Id))
        {
            return FinanceResult<ClaimReconciliationSummary>.Fail(
                FinanceErrorCode.ValidationFailed,
                "Cross-claim payment allocations cannot be reconciled.");
        }

        var activeProofs = proofs.Where(p => p.PmVerificationStatus != PmVerificationStatus.Disputed).ToList();
        if (activeProofs.Any(p => p.AmountPaidMinorUnits <= 0))
        {
            return FinanceResult<ClaimReconciliationSummary>.Fail(
                FinanceErrorCode.ValidationFailed,
                "Payment proof amounts must be positive minor units.");
        }

        if (!LkrMinorUnits.TrySum(
                activeProofs.Select(p => LkrMinorUnits.FromMinorUnits(p.AmountPaidMinorUnits)),
                out var proofTotal,
                out var proofSumErr))
        {
            return FinanceResult<ClaimReconciliationSummary>.Fail(FinanceErrorCode.ValidationFailed, proofSumErr!);
        }

        var verifiedProofs = proofs.Where(p => p.PmVerificationStatus == PmVerificationStatus.VerifiedReceived).ToList();
        if (verifiedProofs.Any(p => p.ReceivedAmountMinorUnits is null or <= 0 || p.ReceivedAmountMinorUnits > p.AmountPaidMinorUnits))
        {
            return FinanceResult<ClaimReconciliationSummary>.Fail(
                FinanceErrorCode.TotalsMismatch,
                "Verified receipt amount must be positive and cannot exceed submitted slip amount.");
        }

        if (!LkrMinorUnits.TrySum(
                verifiedProofs.Select(p => LkrMinorUnits.FromMinorUnits(p.ReceivedAmountMinorUnits!.Value)),
                out var verifiedTotal,
                out var verifiedSumErr))
        {
            return FinanceResult<ClaimReconciliationSummary>.Fail(FinanceErrorCode.ValidationFailed, verifiedSumErr!);
        }

        if (allocations.Any(a => a.AllocatedAmountMinorUnits <= 0))
        {
            return FinanceResult<ClaimReconciliationSummary>.Fail(
                FinanceErrorCode.ValidationFailed,
                "Payment allocations must be positive minor units.");
        }

        if (!LkrMinorUnits.TrySum(
                allocations.Select(a => LkrMinorUnits.FromMinorUnits(a.AllocatedAmountMinorUnits)),
                out var allocatedTotal,
                out var allocSumErr))
        {
            return FinanceResult<ClaimReconciliationSummary>.Fail(FinanceErrorCode.ValidationFailed, allocSumErr!);
        }

        if (allocatedTotal.Value > verifiedTotal.Value)
        {
            return FinanceResult<ClaimReconciliationSummary>.Fail(
                FinanceErrorCode.OverClaimAllocation,
                "Allocated minor units exceed PM-verified received minor units.");
        }

        if (proofTotal.Value > claim.TotalClaimedMinorUnits || verifiedTotal.Value > claim.TotalClaimedMinorUnits)
        {
            return FinanceResult<ClaimReconciliationSummary>.Fail(
                FinanceErrorCode.OverClaimAllocation,
                "Submitted or verified payment amounts exceed claim total.");
        }

        if (!LkrMinorUnits.TrySubtract(
                LkrMinorUnits.FromMinorUnits(claim.TotalClaimedMinorUnits),
                verifiedTotal,
                out var remaining,
                out var remErr))
        {
            return FinanceResult<ClaimReconciliationSummary>.Fail(FinanceErrorCode.ValidationFailed, remErr!);
        }

        var hasPending = proofs.Any(p => p.PmVerificationStatus == PmVerificationStatus.PendingPm);
        var isFullyAllocated = verifiedTotal.Value == allocatedTotal.Value;
        var isBalanced = !hasPending && isFullyAllocated && remaining.Value == 0;

        return FinanceResult<ClaimReconciliationSummary>.Ok(new ClaimReconciliationSummary(
            claim.Id,
            claim.ProjectId,
            CanonicalCurrency,
            claim.TotalClaimedMinorUnits,
            proofTotal.Value,
            verifiedTotal.Value,
            allocatedTotal.Value,
            remaining.Value,
            hasPending,
            isFullyAllocated,
            isBalanced));
    }
}
