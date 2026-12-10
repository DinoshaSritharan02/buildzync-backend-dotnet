using BuildZync.Application.Features.Finance;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.Finance;
using BuildZync.Domain.Modules.Finance;

namespace BuildZync.Application.Tests;

/// <summary>M6-08 — Owner claim projections; draft hidden; no private cost leakage.</summary>
public class OwnerClaimProjectionPolicyTests
{
    private readonly OwnerClaimProjectionPolicy _policy = new();
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    [Fact]
    public void Draft_Is_Hidden_Submitted_And_Decided_Are_Visible()
    {
        var draft = Sample(ClaimStatus.Draft);
        Assert.Null(_policy.Project(ActiveProjectSyntheticFixture.Owner(), draft));

        var submitted = Sample(ClaimStatus.Submitted, submittedAt: Now);
        var submittedDto = _policy.Project(ActiveProjectSyntheticFixture.Owner(), submitted);
        Assert.NotNull(submittedDto);
        Assert.Equal("Submitted", submittedDto!.Status);

        var approved = Sample(ClaimStatus.Approved, submittedAt: Now, approvedAt: Now.AddHours(1));
        var approvedDto = _policy.Project(ActiveProjectSyntheticFixture.Owner(), approved);
        Assert.NotNull(approvedDto);
        Assert.Equal(approved.ApprovedAt, approvedDto!.DecidedAt);

        var rejected = Sample(ClaimStatus.Rejected, submittedAt: Now) with
        {
            RejectionReason = "Too high"
        };
        var rejectedDto = _policy.Project(ActiveProjectSyntheticFixture.Owner(), rejected);
        Assert.NotNull(rejectedDto);
        Assert.Equal("Too high", rejectedDto!.RejectionReason);
    }

    [Fact]
    public void Owner_Dto_Has_No_Private_Commercial_Leakage()
    {
        Assert.Empty(_policy.DetectPrivateFieldLeakage(typeof(OwnerClaimDecisionDto)));
        Assert.Empty(_policy.DetectPrivateFieldLeakage(typeof(ClaimSummaryDto)));
    }

    [Fact]
    public void Summary_Maps_Header_Amounts()
    {
        var claim = Sample(ClaimStatus.Submitted, submittedAt: Now);
        var summary = _policy.ToSummary(claim);

        Assert.Equal(claim.Id, summary.ClaimId);
        Assert.Equal("500000000", summary.BaseAmount.AmountMinorUnits);
        Assert.Equal("75000000", summary.VariationAmount.AmountMinorUnits);
    }

    private static MilestoneClaim Sample(
        ClaimStatus status,
        DateTimeOffset? submittedAt = null,
        DateTimeOffset? approvedAt = null) =>
        new(
            Guid.Parse("cccccccc-cccc-4ccc-8ccc-cccccccccccc"),
            SyntheticFixtureIds.ProjectId,
            SyntheticFixtureIds.FoundationMilestoneId,
            "CLM-2026-003",
            ClaimType.MilestoneStage,
            BaseAmountMinorUnits: 5_000_000_00,
            VariationAmountMinorUnits: 750_000_00,
            UnforeseenAmountMinorUnits: 0,
            TotalClaimedMinorUnits: 5_750_000_00,
            status,
            submittedAt,
            approvedAt,
            RejectionReason: null,
            SourceReferenceId: null,
            ApprovedByOwnerUserId: approvedAt is null ? null : SyntheticFixtureIds.OwnerUserId,
            ClaimVersion: 1,
            RowVersion: 2,
            Now,
            Lines: []);
}
