using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Finance;

namespace BuildZync.Domain.Tests;

/// <summary>
/// M6-08 — claim eligibility, versioning, Owner decision.
/// Acceptance: only eligible amounts; no duplicate claim source; rejection states.
/// </summary>
public class ClaimServiceTests
{
    private static readonly Guid ProjectId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid MilestoneId = Guid.Parse("88888888-8888-4888-8888-888888888888");
    private static readonly Guid VariationId = Guid.Parse("99999999-9999-4999-8999-999999999999");
    private static readonly Guid PmId = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid OwnerId = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid OrgId = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    [Fact]
    public void InApp_Money_Transfer_Is_Denied()
    {
        var denied = ClaimService.RejectInAppMoneyTransfer();
        Assert.False(denied.IsSuccess);
        Assert.Equal(FinanceErrorCode.MoneyTransferDenied, denied.Error!.Code);
    }

    [Fact]
    public void Eligible_Milestone_And_Variation_Lines_Build_Totals()
    {
        var draft = ClaimService.CreateDraft(
            Pm(), ProjectId, "CLM-2026-003", ClaimType.MilestoneStage, MilestoneId, Now).Value!;

        var withBase = ClaimService.AddEligibleLine(
            Pm(), draft, EligibleMilestone(5_000_000_00), [], Now).Value!;
        var withBoth = ClaimService.AddEligibleLine(
            Pm(), withBase, EligibleVariation(750_000_00), [], Now.AddMinutes(1)).Value!;

        Assert.Equal(5_000_000_00, withBoth.BaseAmountMinorUnits);
        Assert.Equal(750_000_00, withBoth.VariationAmountMinorUnits);
        Assert.Equal(5_750_000_00, withBoth.TotalClaimedMinorUnits);
        Assert.Equal(2, withBoth.Lines.Count);
    }

    [Fact]
    public void Ineligible_Or_Zero_Amount_Is_Rejected()
    {
        var draft = ClaimService.CreateDraft(
            Pm(), ProjectId, "CLM-1", ClaimType.MilestoneStage, MilestoneId, Now).Value!;

        var ineligible = ClaimService.AddEligibleLine(
            Pm(), draft,
            new ClaimEligibilitySource(
                ClaimLineSourceType.Milestone, MilestoneId, ClaimLineCategory.Base,
                1_000_000, IsEligible: false, "Not accepted"),
            [], Now);

        Assert.False(ineligible.IsSuccess);
        Assert.Equal(FinanceErrorCode.IneligibleAmount, ineligible.Error!.Code);

        var zero = ClaimService.AddEligibleLine(
            Pm(), draft,
            new ClaimEligibilitySource(
                ClaimLineSourceType.Milestone, MilestoneId, ClaimLineCategory.Base,
                0, IsEligible: true, "Zero"),
            [], Now);

        Assert.False(zero.IsSuccess);
        Assert.Equal(FinanceErrorCode.IneligibleAmount, zero.Error!.Code);
    }

    [Fact]
    public void Duplicate_Claim_Source_Across_Active_Claims_Is_Blocked()
    {
        var first = BuildSubmittedClaim("CLM-A", EligibleMilestone(1_000_000_00));

        var secondDraft = ClaimService.CreateDraft(
            Pm(), ProjectId, "CLM-B", ClaimType.MilestoneStage, MilestoneId, Now.AddHours(1)).Value!;

        var dup = ClaimService.AddEligibleLine(
            Pm(), secondDraft, EligibleMilestone(1_000_000_00), [first], Now.AddHours(1));

        Assert.False(dup.IsSuccess);
        Assert.Equal(FinanceErrorCode.DuplicateClaimSource, dup.Error!.Code);
    }

    [Fact]
    public void Owner_Can_Approve_Submitted_Claim()
    {
        var submitted = BuildSubmittedClaim("CLM-OK", EligibleMilestone(2_000_000_00));

        var approved = ClaimService.Approve(Owner(), submitted, submitted.RowVersion, Now.AddHours(2));

        Assert.True(approved.IsSuccess);
        Assert.Equal(ClaimStatus.Approved, approved.Value!.Status);
        Assert.Equal(OwnerId, approved.Value.ApprovedByOwnerUserId);
        Assert.NotNull(approved.Value.ApprovedAt);
    }

    [Fact]
    public void Owner_Reject_Requires_Reason_And_Sets_Rejected()
    {
        var submitted = BuildSubmittedClaim("CLM-BAD", EligibleMilestone(2_000_000_00));

        var missingReason = ClaimService.Reject(
            Owner(), submitted, "  ", submitted.RowVersion, Now.AddHours(2));
        Assert.False(missingReason.IsSuccess);
        Assert.Equal(FinanceErrorCode.RejectionReasonRequired, missingReason.Error!.Code);

        var rejected = ClaimService.Reject(
            Owner(), submitted, "Amount exceeds accepted progress", submitted.RowVersion, Now.AddHours(2));

        Assert.True(rejected.IsSuccess);
        Assert.Equal(ClaimStatus.Rejected, rejected.Value!.Status);
        Assert.Equal("Amount exceeds accepted progress", rejected.Value.RejectionReason);
        Assert.Null(rejected.Value.ApprovedByOwnerUserId);
    }

    [Fact]
    public void Revision_After_Rejection_Frees_Source_For_New_Version()
    {
        var submitted = BuildSubmittedClaim("CLM-V1", EligibleMilestone(2_000_000_00));
        var rejected = ClaimService.Reject(
            Owner(), submitted, "Revise breakdown", submitted.RowVersion, Now.AddHours(1)).Value!;

        var revision = ClaimService.OpenRevisionAfterRejection(
            Pm(), rejected, "CLM-V2", Now.AddHours(2)).Value!;

        Assert.Equal(2, revision.ClaimVersion);
        Assert.Equal(ClaimStatus.Draft, revision.Status);
        Assert.Empty(revision.Lines);

        var reclaimed = ClaimService.AddEligibleLine(
            Pm(), revision, EligibleMilestone(1_800_000_00), [rejected], Now.AddHours(2));

        Assert.True(reclaimed.IsSuccess);
        Assert.Equal(1_800_000_00, reclaimed.Value!.TotalClaimedMinorUnits);
    }

    [Fact]
    public void Stale_RowVersion_Is_Rejected_On_Submit()
    {
        var draft = ClaimService.CreateDraft(
            Pm(), ProjectId, "CLM-1", ClaimType.MilestoneStage, MilestoneId, Now).Value!;
        var withLine = ClaimService.AddEligibleLine(
            Pm(), draft, EligibleMilestone(500_000_00), [], Now).Value!;

        var stale = ClaimService.Submit(Pm(), withLine, expectedRowVersion: draft.RowVersion, Now);
        Assert.False(stale.IsSuccess);
        Assert.Equal(FinanceErrorCode.StaleVersion, stale.Error!.Code);
    }

    [Fact]
    public void Owner_Cannot_Approve_Draft()
    {
        var draft = ClaimService.CreateDraft(
            Pm(), ProjectId, "CLM-1", ClaimType.MilestoneStage, MilestoneId, Now).Value!;

        var result = ClaimService.Approve(Owner(), draft, draft.RowVersion, Now);
        Assert.False(result.IsSuccess);
        Assert.Equal(FinanceErrorCode.InvalidState, result.Error!.Code);
    }

    [Fact]
    public void Supervisor_Cannot_Draft_Claim()
    {
        var supervisor = new ActorContext(
            Guid.NewGuid(), ActorRole.SiteSupervisor, OrgId, [ProjectId], false);

        var result = ClaimService.CreateDraft(
            supervisor, ProjectId, "CLM-1", ClaimType.MilestoneStage, MilestoneId, Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(FinanceErrorCode.ActorNotInScope, result.Error!.Code);
    }

    private static MilestoneClaim BuildSubmittedClaim(string number, ClaimEligibilitySource source)
    {
        var draft = ClaimService.CreateDraft(
            Pm(), ProjectId, number, ClaimType.MilestoneStage, MilestoneId, Now).Value!;
        var withLine = ClaimService.AddEligibleLine(Pm(), draft, source, [], Now).Value!;
        return ClaimService.Submit(Pm(), withLine, withLine.RowVersion, Now.AddMinutes(5)).Value!;
    }

    private static ClaimEligibilitySource EligibleMilestone(long amount) =>
        new(ClaimLineSourceType.Milestone, MilestoneId, ClaimLineCategory.Base,
            amount, IsEligible: true, "Foundation accepted");

    private static ClaimEligibilitySource EligibleVariation(long amount) =>
        new(ClaimLineSourceType.Variation, VariationId, ClaimLineCategory.Variation,
            amount, IsEligible: true, "Approved variation VR-01");

    private static ActorContext Pm() =>
        new(PmId, ActorRole.ContractorPm, OrgId, [ProjectId], false);

    private static ActorContext Owner() =>
        new(OwnerId, ActorRole.ProjectOwner, null, [ProjectId], false);
}
