using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Finance;

namespace BuildZync.Domain.Tests;

/// <summary>
/// M6-09 — remittance proof, partials, PM verify, reconcile.
/// Acceptance: Proof ≠ receipt; amount reconciliation; duplicates; multiple partials.
/// </summary>
public class PaymentProofServiceTests
{
    private static readonly Guid ProjectId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid MilestoneId = Guid.Parse("88888888-8888-4888-8888-888888888888");
    private static readonly Guid PmId = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid OwnerId = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid OrgId = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");
    private static readonly DateOnly PayDate = new(2026, 11, 18);

    [Fact]
    public void Owner_Proof_Stays_PendingPm_Proof_Is_Not_Receipt()
    {
        var claim = ApprovedClaim(1_000_000_00);

        var result = PaymentProofService.SubmitOwnerProof(
            Owner(), claim, "CBC-TXN-902188", PaymentMethod.BankTransfer, "Commercial Bank",
            400_000_00, PayDate, "org/proj/slips/cbc-1.pdf", [], Now);

        Assert.True(result.IsSuccess);
        Assert.Equal(PmVerificationStatus.PendingPm, result.Value!.Record.PmVerificationStatus);
        Assert.Null(result.Value.Record.ReceivedAmountMinorUnits);
        Assert.Equal(ExternalPaymentEventType.OwnerSent, result.Value.Event.EventType);
        Assert.Equal(ClaimStatus.PartiallyPaid, result.Value.Claim.Status);

        var proofAsReceipt = PaymentProofService.RejectTreatingProofAsReceipt(result.Value.Record);
        Assert.False(proofAsReceipt.IsSuccess);
        Assert.Equal(FinanceErrorCode.ProofNotReceipt, proofAsReceipt.Error!.Code);
    }

    [Fact]
    public void Duplicate_PaymentRef_Is_Rejected()
    {
        var claim = ApprovedClaim(1_000_000_00);
        var first = PaymentProofService.SubmitOwnerProof(
            Owner(), claim, "CBC-TXN-1", PaymentMethod.BankTransfer, "HNB",
            300_000_00, PayDate, null, [], Now).Value!;

        var dup = PaymentProofService.SubmitOwnerProof(
            Owner(), first.Claim, "cbc-txn-1", PaymentMethod.BankTransfer, "HNB",
            200_000_00, PayDate, null, [first.Record], Now.AddMinutes(1));

        Assert.False(dup.IsSuccess);
        Assert.Equal(FinanceErrorCode.DuplicatePaymentRef, dup.Error!.Code);
    }

    [Fact]
    public void Multiple_Partials_Then_Pm_Attest_Then_Reconcile()
    {
        var claim = ApprovedClaim(1_000_000_00);

        var p1 = PaymentProofService.SubmitOwnerProof(
            Owner(), claim, "TXN-1", PaymentMethod.OnlineBanking, "Sampath",
            400_000_00, PayDate, "org/proj/s1.pdf", [], Now).Value!;

        var p2 = PaymentProofService.SubmitOwnerProof(
            Owner(), p1.Claim, "TXN-2", PaymentMethod.OnlineBanking, "Sampath",
            600_000_00, PayDate, "org/proj/s2.pdf", [p1.Record], Now.AddMinutes(1)).Value!;

        Assert.Equal(ClaimStatus.Sent, p2.Claim.Status);

        // Cannot reconcile on proofs alone
        var tooEarly = PaymentProofService.ReconcileClaim(
            Pm(), p2.Claim, [p1.Record, p2.Record], [], Now.AddHours(1));
        Assert.False(tooEarly.IsSuccess);
        Assert.Equal(FinanceErrorCode.ProofNotReceipt, tooEarly.Error!.Code);

        var a1 = PaymentProofService.AttestPmReceived(
            Pm(), p2.Claim, p1.Record, 400_000_00, [p2.Record], Now.AddHours(2)).Value!;
        var a2 = PaymentProofService.AttestPmReceived(
            Pm(), a1.Claim, p2.Record, 600_000_00, [a1.Record], Now.AddHours(3)).Value!;

        Assert.Equal(PmVerificationStatus.VerifiedReceived, a2.Record.PmVerificationStatus);
        Assert.Equal(ClaimStatus.PartiallyReconciled, a2.Claim.Status);
        Assert.NotNull(a2.Allocation);

        var reconciled = PaymentProofService.ReconcileClaim(
            Pm(),
            a2.Claim,
            [a1.Record, a2.Record],
            [a1.Allocation!, a2.Allocation!],
            Now.AddHours(4)).Value!;

        Assert.Equal(ClaimStatus.Reconciled, reconciled.Claim.Status);
        Assert.All(reconciled.Records, r => Assert.NotNull(r.ReconciledAt));
        Assert.Equal(ExternalPaymentEventType.Reconciled, reconciled.Event.EventType);
    }

    [Fact]
    public void Proof_Amount_Over_Claim_Total_Is_Rejected()
    {
        var claim = ApprovedClaim(500_000_00);

        var result = PaymentProofService.SubmitOwnerProof(
            Owner(), claim, "TXN-X", PaymentMethod.Cheque, "HNB",
            600_000_00, PayDate, null, [], Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(FinanceErrorCode.OverClaimAllocation, result.Error!.Code);
    }

    [Fact]
    public void Public_Slip_Url_Is_Forbidden()
    {
        var claim = ApprovedClaim(500_000_00);

        var result = PaymentProofService.SubmitOwnerProof(
            Owner(), claim, "TXN-Y", PaymentMethod.BankTransfer, "CBC",
            100_000_00, PayDate, "https://cdn.example/slip.pdf", [], Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(FinanceErrorCode.PublicUrlForbidden, result.Error!.Code);
    }

    [Fact]
    public void Pm_Can_Dispute_Pending_Proof()
    {
        var claim = ApprovedClaim(500_000_00);
        var proof = PaymentProofService.SubmitOwnerProof(
            Owner(), claim, "TXN-D", PaymentMethod.CashDeposit, "CBC",
            200_000_00, PayDate, null, [], Now).Value!;

        var disputed = PaymentProofService.DisputeProof(
            Pm(), proof.Claim, proof.Record, "Slip unreadable", Now.AddHours(1));

        Assert.True(disputed.IsSuccess);
        Assert.Equal(PmVerificationStatus.Disputed, disputed.Value!.Record.PmVerificationStatus);
        Assert.Equal(ClaimStatus.Disputed, disputed.Value.Claim.Status);
    }

    [Fact]
    public void Draft_Claim_Cannot_Receive_Proof()
    {
        var draft = ClaimService.CreateDraft(
            Pm(), ProjectId, "CLM-D", ClaimType.MilestoneStage, MilestoneId, Now).Value!;

        var result = PaymentProofService.SubmitOwnerProof(
            Owner(), draft, "TXN-Z", PaymentMethod.BankTransfer, "CBC",
            100_000_00, PayDate, null, [], Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(FinanceErrorCode.InvalidState, result.Error!.Code);
    }

    [Fact]
    public void Received_Amount_Cannot_Exceed_Slip_Amount()
    {
        var claim = ApprovedClaim(1_000_000_00);
        var proof = PaymentProofService.SubmitOwnerProof(
            Owner(), claim, "TXN-R", PaymentMethod.BankTransfer, "CBC",
            300_000_00, PayDate, null, [], Now).Value!;

        var result = PaymentProofService.AttestPmReceived(
            Pm(), proof.Claim, proof.Record, 350_000_00, [], Now.AddHours(1));

        Assert.False(result.IsSuccess);
        Assert.Equal(FinanceErrorCode.ValidationFailed, result.Error!.Code);
    }

    private static MilestoneClaim ApprovedClaim(long totalMinorUnits)
    {
        var draft = ClaimService.CreateDraft(
            Pm(), ProjectId, "CLM-PAY-1", ClaimType.MilestoneStage, MilestoneId, Now).Value!;

        var source = new ClaimEligibilitySource(
            ClaimLineSourceType.Milestone, MilestoneId, ClaimLineCategory.Base,
            totalMinorUnits, true, "Accepted milestone");

        var withLine = ClaimService.AddEligibleLine(Pm(), draft, source, [], Now).Value!;
        var submitted = ClaimService.Submit(Pm(), withLine, withLine.RowVersion, Now.AddMinutes(1)).Value!;
        return ClaimService.Approve(Owner(), submitted, submitted.RowVersion, Now.AddMinutes(2)).Value!;
    }

    private static ActorContext Pm() =>
        new(PmId, ActorRole.ContractorPm, OrgId, [ProjectId], false);

    private static ActorContext Owner() =>
        new(OwnerId, ActorRole.ProjectOwner, null, [ProjectId], false);
}
