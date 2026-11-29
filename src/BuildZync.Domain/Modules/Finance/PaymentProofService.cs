using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.Finance;

/// <summary>
/// M6-09 external remittance proof, partials, PM receipt attestation and reconciliation.
/// Proof ≠ receipt. App never transfers money.
/// </summary>
public static class PaymentProofService
{
    public static FinanceResult<PaymentProofResult> SubmitOwnerProof(
        ActorContext owner,
        MilestoneClaim claim,
        string paymentRef,
        PaymentMethod paymentMethod,
        string bankName,
        long amountPaidMinorUnits,
        DateOnly paymentDate,
        string? slipObjectKey,
        IReadOnlyList<ExternalPaymentRecord> existingProofsForClaim,
        DateTimeOffset createdAt,
        Guid? recordId = null,
        Guid? eventId = null,
        Guid? slipFileAssetId = null)
    {
        var scope = ClaimActorScopePolicy.EnsureAssignedOwner(owner, claim.ProjectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        if (claim.Status is not (
            ClaimStatus.Approved or
            ClaimStatus.Sent or
            ClaimStatus.PartiallyPaid or
            ClaimStatus.PartiallyReconciled))
        {
            return FinanceResult<PaymentProofResult>.Fail(
                FinanceErrorCode.InvalidState,
                $"Owner can submit remittance proof only against an approved/open claim; was {claim.Status}.");
        }

        if (string.IsNullOrWhiteSpace(paymentRef) || string.IsNullOrWhiteSpace(bankName))
        {
            return FinanceResult<PaymentProofResult>.Fail(
                FinanceErrorCode.ValidationFailed,
                "payment_ref and bank_name are required.");
        }

        if (amountPaidMinorUnits <= 0)
        {
            return FinanceResult<PaymentProofResult>.Fail(
                FinanceErrorCode.ValidationFailed,
                "amount_paid_minor_units must be greater than zero.");
        }

        var keyCheck = ValidatePrivateSlipKey(slipObjectKey);
        if (!keyCheck.IsSuccess)
            return Fail(keyCheck.Error!);

        var normalisedRef = paymentRef.Trim();
        if (existingProofsForClaim.Any(p =>
                string.Equals(p.PaymentRef, normalisedRef, StringComparison.OrdinalIgnoreCase)))
        {
            return FinanceResult<PaymentProofResult>.Fail(
                FinanceErrorCode.DuplicatePaymentRef,
                $"payment_ref '{normalisedRef}' was already submitted for this claim.");
        }

        var provenTotal = SumProofAmounts(existingProofsForClaim) + amountPaidMinorUnits;
        if (provenTotal > claim.TotalClaimedMinorUnits)
        {
            return FinanceResult<PaymentProofResult>.Fail(
                FinanceErrorCode.OverClaimAllocation,
                "Submitted proof amounts would exceed the claim total.");
        }

        var record = new ExternalPaymentRecord(
            recordId ?? Guid.NewGuid(),
            claim.Id,
            claim.ProjectId,
            normalisedRef,
            paymentMethod,
            bankName.Trim(),
            amountPaidMinorUnits,
            paymentDate,
            keyCheck.Value,
            slipFileAssetId,
            PmVerificationStatus.PendingPm,
            VerifiedByPmUserId: null,
            VerifiedAt: null,
            ReceivedAmountMinorUnits: null,
            ReconciledAt: null,
            Notes: null,
            createdAt);

        // Proof alone is NOT receipt / NOT settlement
        var nextClaimStatus = provenTotal < claim.TotalClaimedMinorUnits
            ? ClaimStatus.PartiallyPaid
            : ClaimStatus.Sent;

        var nextClaim = claim with
        {
            Status = nextClaimStatus,
            RowVersion = claim.RowVersion + 1
        };

        var evt = new ExternalPaymentEvent(
            eventId ?? Guid.NewGuid(),
            claim.ProjectId,
            claim.Id,
            record.Id,
            owner.UserId,
            nameof(ActorRole.ProjectOwner),
            ExternalPaymentEventType.OwnerSent,
            amountPaidMinorUnits,
            createdAt);

        return FinanceResult<PaymentProofResult>.Ok(new PaymentProofResult(record, evt, nextClaim));
    }

    /// <summary>
    /// Explicit guard: Owner proof submission must not be treated as PM receipt.
    /// </summary>
    public static FinanceResult<object> RejectTreatingProofAsReceipt(ExternalPaymentRecord record)
    {
        if (record.PmVerificationStatus == PmVerificationStatus.PendingPm ||
            record.ReceivedAmountMinorUnits is null)
        {
            return FinanceResult<object>.Fail(
                FinanceErrorCode.ProofNotReceipt,
                $"Proof '{record.PaymentRef}' is PendingPm — bank-slip proof ≠ PM receipt attestation.");
        }

        return FinanceResult<object>.Ok(new object());
    }

    public static FinanceResult<PaymentProofResult> AttestPmReceived(
        ActorContext pm,
        MilestoneClaim claim,
        ExternalPaymentRecord proof,
        long receivedAmountMinorUnits,
        IReadOnlyList<ExternalPaymentRecord> otherProofsForClaim,
        DateTimeOffset verifiedAt,
        string? notes = null,
        Guid? eventId = null,
        Guid? allocationId = null)
    {
        var scope = ClaimActorScopePolicy.EnsureAssignedPm(pm, claim.ProjectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        if (proof.ClaimId != claim.Id || proof.ProjectId != claim.ProjectId)
        {
            return FinanceResult<PaymentProofResult>.Fail(
                FinanceErrorCode.ValidationFailed,
                "Payment proof does not belong to the supplied claim.");
        }

        if (proof.PmVerificationStatus != PmVerificationStatus.PendingPm)
        {
            return FinanceResult<PaymentProofResult>.Fail(
                FinanceErrorCode.InvalidState,
                $"Only PendingPm proofs can be attested; was {proof.PmVerificationStatus}.");
        }

        if (receivedAmountMinorUnits <= 0)
        {
            return FinanceResult<PaymentProofResult>.Fail(
                FinanceErrorCode.ValidationFailed,
                "received_amount_minor_units must be greater than zero.");
        }

        if (receivedAmountMinorUnits > proof.AmountPaidMinorUnits)
        {
            return FinanceResult<PaymentProofResult>.Fail(
                FinanceErrorCode.ValidationFailed,
                "received_amount cannot exceed the Owner slip amount_paid.");
        }

        var alreadyReceived = SumReceivedAmounts(otherProofsForClaim.Where(p => p.Id != proof.Id));
        if (alreadyReceived + receivedAmountMinorUnits > claim.TotalClaimedMinorUnits)
        {
            return FinanceResult<PaymentProofResult>.Fail(
                FinanceErrorCode.OverClaimAllocation,
                "Received amounts would exceed the claim total.");
        }

        var verified = proof with
        {
            PmVerificationStatus = PmVerificationStatus.VerifiedReceived,
            VerifiedByPmUserId = pm.UserId,
            VerifiedAt = verifiedAt,
            ReceivedAmountMinorUnits = receivedAmountMinorUnits,
            Notes = string.IsNullOrWhiteSpace(notes) ? proof.Notes : notes.Trim()
        };

        var receivedEvent = new ExternalPaymentEvent(
            eventId ?? Guid.NewGuid(),
            claim.ProjectId,
            claim.Id,
            proof.Id,
            pm.UserId,
            nameof(ActorRole.ContractorPm),
            ExternalPaymentEventType.ContractorReceived,
            receivedAmountMinorUnits,
            verifiedAt);

        var allocation = new PaymentAllocation(
            allocationId ?? Guid.NewGuid(),
            receivedEvent.Id,
            claim.Id,
            receivedAmountMinorUnits,
            pm.UserId,
            verifiedAt);

        var allVerified = otherProofsForClaim
            .Where(p => p.Id != proof.Id)
            .Append(verified)
            .ToList();

        var receivedTotal = SumReceivedAmounts(allVerified);
        // Full receipt attested still requires explicit ReconcileClaim — Proof/Receipt ≠ Reconciled
        var nextStatus = receivedTotal >= claim.TotalClaimedMinorUnits
            ? ClaimStatus.PartiallyReconciled
            : ClaimStatus.PartiallyPaid;

        var nextClaim = claim with
        {
            Status = nextStatus,
            RowVersion = claim.RowVersion + 1
        };

        return FinanceResult<PaymentProofResult>.Ok(
            new PaymentProofResult(verified, receivedEvent, nextClaim, allocation));
    }

    public static FinanceResult<PaymentProofResult> DisputeProof(
        ActorContext pm,
        MilestoneClaim claim,
        ExternalPaymentRecord proof,
        string disputeNotes,
        DateTimeOffset disputedAt,
        Guid? eventId = null)
    {
        var scope = ClaimActorScopePolicy.EnsureAssignedPm(pm, claim.ProjectId);
        if (!scope.IsSuccess)
            return Fail(scope.Error!);

        if (proof.PmVerificationStatus != PmVerificationStatus.PendingPm)
        {
            return FinanceResult<PaymentProofResult>.Fail(
                FinanceErrorCode.InvalidState,
                $"Only PendingPm proofs can be disputed; was {proof.PmVerificationStatus}.");
        }

        if (string.IsNullOrWhiteSpace(disputeNotes))
        {
            return FinanceResult<PaymentProofResult>.Fail(
                FinanceErrorCode.ValidationFailed,
                "dispute notes are required.");
        }

        var disputed = proof with
        {
            PmVerificationStatus = PmVerificationStatus.Disputed,
            Notes = disputeNotes.Trim(),
            VerifiedByPmUserId = pm.UserId,
            VerifiedAt = disputedAt
        };

        var evt = new ExternalPaymentEvent(
            eventId ?? Guid.NewGuid(),
            claim.ProjectId,
            claim.Id,
            proof.Id,
            pm.UserId,
            nameof(ActorRole.ContractorPm),
            ExternalPaymentEventType.Disputed,
            proof.AmountPaidMinorUnits,
            disputedAt);

        var nextClaim = claim with
        {
            Status = ClaimStatus.Disputed,
            RowVersion = claim.RowVersion + 1
        };

        return FinanceResult<PaymentProofResult>.Ok(new PaymentProofResult(disputed, evt, nextClaim));
    }

    /// <summary>
    /// Reconcile only after verified receipts (and allocations) cover the claim total.
    /// Proof submission alone never reconciles.
    /// </summary>
    public static FinanceResult<(MilestoneClaim Claim, ExternalPaymentEvent Event, IReadOnlyList<ExternalPaymentRecord> Records)> ReconcileClaim(
        ActorContext pm,
        MilestoneClaim claim,
        IReadOnlyList<ExternalPaymentRecord> proofsForClaim,
        IReadOnlyList<PaymentAllocation> allocationsForClaim,
        DateTimeOffset reconciledAt,
        Guid? eventId = null)
    {
        var scope = ClaimActorScopePolicy.EnsureAssignedPm(pm, claim.ProjectId);
        if (!scope.IsSuccess)
        {
            return FinanceResult<(MilestoneClaim, ExternalPaymentEvent, IReadOnlyList<ExternalPaymentRecord>)>.Fail(
                scope.Error!.Code, scope.Error.Message);
        }

        if (claim.Status is not (
            ClaimStatus.Approved or
            ClaimStatus.Sent or
            ClaimStatus.PartiallyPaid or
            ClaimStatus.PartiallyReconciled) || claim.TotalClaimedMinorUnits <= 0)
        {
            return FinanceResult<(MilestoneClaim, ExternalPaymentEvent, IReadOnlyList<ExternalPaymentRecord>)>.Fail(
                FinanceErrorCode.InvalidState,
                "Only an Owner-approved claim with a positive total amount can be reconciled.");
        }

        if (proofsForClaim.Any(p => p.PmVerificationStatus == PmVerificationStatus.PendingPm))
        {
            return FinanceResult<(MilestoneClaim, ExternalPaymentEvent, IReadOnlyList<ExternalPaymentRecord>)>.Fail(
                FinanceErrorCode.ProofNotReceipt,
                "Cannot reconcile while any bank-slip proof is still PendingPm (proof ≠ receipt).");
        }

        var receivedTotal = SumReceivedAmounts(proofsForClaim);
        var allocatedTotal = allocationsForClaim.Sum(a => a.AllocatedAmountMinorUnits);

        if (receivedTotal != allocatedTotal)
        {
            return FinanceResult<(MilestoneClaim, ExternalPaymentEvent, IReadOnlyList<ExternalPaymentRecord>)>.Fail(
                FinanceErrorCode.TotalsMismatch,
                "Verified received amounts do not match payment allocations.");
        }

        if (receivedTotal != claim.TotalClaimedMinorUnits)
        {
            return FinanceResult<(MilestoneClaim, ExternalPaymentEvent, IReadOnlyList<ExternalPaymentRecord>)>.Fail(
                FinanceErrorCode.TotalsMismatch,
                $"Reconcile requires received total {claim.TotalClaimedMinorUnits}; was {receivedTotal}.");
        }

        var stamped = proofsForClaim
            .Select(p => p with { ReconciledAt = reconciledAt })
            .ToList();

        var nextClaim = claim with
        {
            Status = ClaimStatus.Reconciled,
            RowVersion = claim.RowVersion + 1
        };

        var evt = new ExternalPaymentEvent(
            eventId ?? Guid.NewGuid(),
            claim.ProjectId,
            claim.Id,
            PaymentRecordId: null,
            pm.UserId,
            nameof(ActorRole.ContractorPm),
            ExternalPaymentEventType.Reconciled,
            receivedTotal,
            reconciledAt);

        return FinanceResult<(MilestoneClaim, ExternalPaymentEvent, IReadOnlyList<ExternalPaymentRecord>)>.Ok(
            (nextClaim, evt, stamped));
    }

    public static long SumProofAmounts(IEnumerable<ExternalPaymentRecord> proofs) =>
        proofs
            .Where(p => p.PmVerificationStatus != PmVerificationStatus.Disputed)
            .Sum(p => p.AmountPaidMinorUnits);

    public static long SumReceivedAmounts(IEnumerable<ExternalPaymentRecord> proofs) =>
        proofs
            .Where(p => p.PmVerificationStatus == PmVerificationStatus.VerifiedReceived)
            .Sum(p => p.ReceivedAmountMinorUnits ?? 0);

    private static FinanceResult<string?> ValidatePrivateSlipKey(string? slipObjectKey)
    {
        if (slipObjectKey is null)
            return FinanceResult<string?>.Ok(null);

        if (string.IsNullOrWhiteSpace(slipObjectKey) ||
            slipObjectKey.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            slipObjectKey.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return FinanceResult<string?>.Fail(
                FinanceErrorCode.PublicUrlForbidden,
                "slip object_key must be a private storage key, not a public URL.");
        }

        return FinanceResult<string?>.Ok(slipObjectKey.Trim());
    }

    private static FinanceResult<PaymentProofResult> Fail(FinanceError error) =>
        FinanceResult<PaymentProofResult>.Fail(error.Code, error.Message);
}
