using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Advisory;
using BuildZync.Domain.Modules.FieldOperations.Media;
using BuildZync.Domain.Modules.Finance;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Shared;
using BuildZync.Domain.Modules.Tender;

namespace BuildZync.Domain.Tests;

/// <summary>
/// Unit tests covering M2-12 multi-line BOQ drafting, M5-14 storage key/namespace/idempotency rules,
/// and M6-21 checked LKR minor-unit arithmetic, fail-closed tax/rounding gates, and claim reconciliation.
/// </summary>
public class SprintRemainingDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void LkrMinorUnits_checked_subtraction_sum_exact_multiplication_and_fail_closed_policies()
    {
        Assert.True(LkrMinorUnits.TrySubtract(
            LkrMinorUnits.FromMinorUnits(500_000),
            LkrMinorUnits.FromMinorUnits(125_000),
            out var diff,
            out _));
        Assert.Equal(375_000L, diff.Value);

        Assert.False(LkrMinorUnits.TrySubtract(
            LkrMinorUnits.FromMinorUnits(long.MinValue),
            LkrMinorUnits.FromMinorUnits(1),
            out _,
            out var subOverflow));
        Assert.Contains("64-bit", subOverflow, StringComparison.Ordinal);

        Assert.False(LkrMinorUnits.TrySum(
            [LkrMinorUnits.FromMinorUnits(long.MaxValue), LkrMinorUnits.FromMinorUnits(10)],
            out _,
            out var sumOverflow));
        Assert.Contains("64-bit", sumOverflow, StringComparison.Ordinal);

        Assert.True(LkrMinorUnits.TryMultiplyQuantityExact(2.5m, 1000, out var exact, out _));
        Assert.Equal(2500L, exact.Value);

        Assert.True(LkrMinorUnits.TryMultiplyQuantityExact(1.33m, 100, out var exactCents, out _));
        Assert.Equal(133L, exactCents.Value);
        Assert.False(LkrMinorUnits.TryMultiplyQuantityExact(1.333m, 100, out _, out var roundingErr));
        Assert.Contains("approved rounding mode", roundingErr, StringComparison.Ordinal);

        Assert.True(LkrMinorUnits.TryMultiplyQuantityRounded(1.335m, 100, out var roundedQty, out _));
        Assert.Equal(134L, roundedQty.Value);

        Assert.True(LkrMinorUnits.TryCalculateTax(LkrMinorUnits.FromMinorUnits(100_000), 18m, out var taxAmount, out _));
        Assert.Equal(18_000L, taxAmount.Value);

        Assert.True(LkrMinorUnits.TryRound(12.5m, out var roundedHalfUp, out _));
        Assert.Equal(13L, roundedHalfUp.Value);
    }

    [Fact]
    public void FinanceReconciliationCalculator_enforces_lkr_project_scope_proof_vs_receipt_and_allocation_balance()
    {
        var projectId = Guid.NewGuid();
        var otherProjectId = Guid.NewGuid();
        var claimId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        var claim = new MilestoneClaim(
            claimId,
            projectId,
            MilestoneId: Guid.NewGuid(),
            ClaimNumber: "CLM-001",
            ClaimType: ClaimType.MilestoneStage,
            BaseAmountMinorUnits: 1_000_000,
            VariationAmountMinorUnits: 0,
            UnforeseenAmountMinorUnits: 0,
            TotalClaimedMinorUnits: 1_000_000,
            Status: ClaimStatus.Approved,
            SubmittedAt: Now,
            ApprovedAt: Now,
            RejectionReason: null,
            SourceReferenceId: null,
            ApprovedByOwnerUserId: userId,
            ClaimVersion: 1,
            RowVersion: 1,
            CreatedAt: Now,
            Lines: []);

        var pendingProof = new ExternalPaymentRecord(
            Guid.NewGuid(), claimId, projectId, "SLIP-1", PaymentMethod.BankTransfer, "BOC",
            600_000, DateOnly.FromDateTime(Now.UtcDateTime), "projects/test/slip1.pdf", null,
            PmVerificationStatus.PendingPm, null, null, null, null, null, Now);

        var partialSummary = FinanceReconciliationCalculator.SummarizeClaim(claim, [pendingProof], []);
        Assert.True(partialSummary.IsSuccess);
        Assert.True(partialSummary.Value!.HasPendingProofs);
        Assert.False(partialSummary.Value.IsBalanced);
        Assert.Equal(600_000, partialSummary.Value.ActiveProofTotalMinorUnits);
        Assert.Equal(0, partialSummary.Value.VerifiedReceivedTotalMinorUnits);
        Assert.Equal(1_000_000, partialSummary.Value.RemainingToReceiveMinorUnits);

        var verifiedProof = pendingProof with
        {
            AmountPaidMinorUnits = 1_000_000,
            PmVerificationStatus = PmVerificationStatus.VerifiedReceived,
            VerifiedByPmUserId = userId,
            VerifiedAt = Now,
            ReceivedAmountMinorUnits = 1_000_000
        };
        var allocation = new PaymentAllocation(Guid.NewGuid(), Guid.NewGuid(), claimId, 1_000_000, userId, Now);

        var balanced = FinanceReconciliationCalculator.SummarizeClaim(claim, [verifiedProof], [allocation]);
        Assert.True(balanced.IsSuccess);
        Assert.True(balanced.Value!.IsBalanced);
        Assert.True(balanced.Value.IsFullyAllocated);
        Assert.Equal(0, balanced.Value.RemainingToReceiveMinorUnits);

        var wrongCurrency = FinanceReconciliationCalculator.SummarizeClaim(claim, [verifiedProof], [allocation], "USD");
        Assert.False(wrongCurrency.IsSuccess);
        Assert.Equal(FinanceErrorCode.ValidationFailed, wrongCurrency.Error!.Code);

        var crossProjectProof = verifiedProof with { ProjectId = otherProjectId };
        var crossProject = FinanceReconciliationCalculator.SummarizeClaim(claim, [crossProjectProof], [allocation]);
        Assert.False(crossProject.IsSuccess);
        Assert.Equal(FinanceErrorCode.ValidationFailed, crossProject.Error!.Code);

        var overAllocation = allocation with { AllocatedAmountMinorUnits = 1_100_000 };
        var overAllocated = FinanceReconciliationCalculator.SummarizeClaim(claim, [verifiedProof], [overAllocation]);
        Assert.False(overAllocated.IsSuccess);
        Assert.Equal(FinanceErrorCode.OverClaimAllocation, overAllocated.Error!.Code);
    }

    [Theory]
    [InlineData("http://cdn.example/file.jpg")]
    [InlineData("https://bucket.example/file.jpg")]
    [InlineData("s3://private-bucket/file.jpg")]
    [InlineData("intent://1111/1/none/none")]
    [InlineData("data:image/png;base64,AAAA")]
    [InlineData("projects/org/../secret.jpg")]
    [InlineData("projects\\org\\secret.jpg")]
    [InlineData("/leading/slash.jpg")]
    [InlineData("projects/org/file.jpg?token=leak")]
    public void EvidenceMediaService_rejects_public_urls_schemes_and_traversal_object_keys(string badKey)
    {
        var result = EvidenceMediaService.ValidatePrivateObjectKey(badKey);
        Assert.False(result.IsSuccess);
        Assert.Equal(MediaErrorCode.PublicUrlForbidden, result.Error!.Code);
    }

    [Fact]
    public void EvidenceMediaService_enforces_namespace_sha256_and_idempotent_completion()
    {
        var projectId = Guid.Parse("11111111-1111-4111-8111-111111111111");
        var otherProjectId = Guid.Parse("99999999-9999-4999-8999-999999999999");
        var orgId = Guid.Parse("22222222-2222-4222-8222-222222222222");
        var actor = new ActorContext(Guid.NewGuid(), ActorRole.SiteSupervisor, orgId, [projectId], false);
        var sha = new string('a', 64);

        var intent = EvidenceMediaService.CreateUploadIntent(actor, projectId, Guid.NewGuid(), "image/jpeg", 4096, Now).Value!;
        var validKey = $"projects/{projectId:N}/tasks/photo.jpg";
        var wrongKey = $"projects/{otherProjectId:N}/tasks/photo.jpg";

        Assert.Equal(
            MediaErrorCode.ActorNotInScope,
            EvidenceMediaService.CompleteUploadIdempotent(intent, null, wrongKey, sha, FileAccessClass.SupervisorInternal, orgId, Now).Error!.Code);

        Assert.Equal(
            MediaErrorCode.InvalidFileType,
            EvidenceMediaService.CompleteUploadIdempotent(intent, null, validKey, "not-a-sha", FileAccessClass.SupervisorInternal, orgId, Now).Error!.Code);

        var first = EvidenceMediaService.CompleteUploadIdempotent(intent, null, validKey, sha, FileAccessClass.SupervisorInternal, orgId, Now);
        Assert.True(first.IsSuccess);
        Assert.False(first.Value!.WasReplay);

        var replay = EvidenceMediaService.CompleteUploadIdempotent(
            first.Value.Intent, first.Value.Asset, validKey, sha, FileAccessClass.SupervisorInternal, orgId, Now);
        Assert.True(replay.IsSuccess);
        Assert.True(replay.Value!.WasReplay);
        Assert.Equal(first.Value.Asset.Id, replay.Value.Asset.Id);

        var conflict = EvidenceMediaService.CompleteUploadIdempotent(
            first.Value.Intent, first.Value.Asset, validKey, new string('b', 64), FileAccessClass.SupervisorInternal, orgId, Now);
        Assert.False(conflict.IsSuccess);
        Assert.Equal(MediaErrorCode.IntentNotPending, conflict.Error!.Code);
    }

    [Fact]
    public void BoqDraftRules_splits_multi_item_assumptions_and_stays_unpriced()
    {
        var project = new Project
        {
            Id = "prj_1",
            OwnerUserId = "usr_1",
            Title = "Villa",
            ProjectCode = "V1",
            ProjectType = "Residential",
            Location = "Colombo",
            District = "Colombo",
            Status = "Draft",
            CreatedAt = Now,
            UpdatedAt = Now
        };
        var invite = new TenderInvitation
        {
            Id = "tin_1",
            ProjectId = "prj_1",
            OrgId = "org_1",
            InvitedByUserId = "usr_1",
            TenderTitle = "Villa Tender",
            TenderRefNo = "TND-1",
            Status = "Accepted",
            SubmissionDeadline = new DateOnly(2026, 12, 20),
            CreatedAt = Now,
            UpdatedAt = Now,
            TenderRoundId = "rnd_1"
        };
        var vaultEvidence = VaultQueryOutcome.Ready(
            AdvisoryDisposition.Ephemeral("buildzync.internal.ai-07.v1", AdvisorySafety.EvaluateQuota(null)),
            "Evidence",
            [new VaultCitation("doc_1", "chk_1", "Clay tile roofing labor specification", "2026-11-29T09:00:00.0000000Z")],
            "offline",
            []);

        var drafted = BoqDraftRules.Draft(
            "org_1",
            project,
            invite,
            vaultEvidence,
            new BoqDraftInput("prj_1", "Clay tile roofing; Perimeter boundary wall", "100", null, null, null, null),
            AdvisorySafety.EvaluateQuota(null));

        Assert.True(drafted.Succeeded);
        Assert.True(drafted.RequiresPmReview);
        Assert.False(drafted.QuotationSubmitted);
        Assert.Equal(2, drafted.Lines!.Count);
        Assert.All(drafted.Lines, l =>
        {
            Assert.Null(l.RateMinorUnits);
            Assert.Null(l.AmountMinorUnits);
        });
        Assert.Single(drafted.Lines[0].Citations);
    }
}
