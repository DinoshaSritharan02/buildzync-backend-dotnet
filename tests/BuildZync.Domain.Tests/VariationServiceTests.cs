using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.DecisionsVariations;

namespace BuildZync.Domain.Tests;

/// <summary>
/// M6-12 — variation draft → PM proposal → exact-version Owner decision → once-only baseline.
/// Acceptance: stale version, unauthorized approval, duplicate baseline-post.
/// </summary>
public class VariationServiceTests
{
    private static readonly Guid ProjectId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid AgreementId = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
    private static readonly Guid PmId = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid OwnerId = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid OrgId = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    [Fact]
    public void Full_Path_Applies_Baseline_Once()
    {
        var draft = VariationService.CreateDraft(
            Pm(), ProjectId, "VAR-2026-004", "Rooftop Pergola", "Add timber pergola",
            1_500_000_00, timeImpactDays: 7, Now).Value!;

        var proposed = VariationService.ProposeToOwner(
            Pm(), draft, draft.RowVersion, Now.AddMinutes(1)).Value!;

        Assert.Equal(VariationStatus.PendingReview, proposed.Status);
        Assert.Equal(1, proposed.ProposalVersion);

        var approved = VariationService.OwnerApprove(
            Owner(), proposed, expectedProposalVersion: 1, proposed.RowVersion, Now.AddHours(1)).Value!;

        Assert.Equal(VariationStatus.Approved, approved.Status);
        Assert.Equal(OwnerId, approved.DecidedByOwnerUserId);

        var applied = VariationService.ApplyToBaseline(
            Pm(), approved, AgreementId, currentContractValueMinorUnits: 45_000_000_00,
            existingAdjustments: [], approved.RowVersion, Now.AddHours(2)).Value!;

        Assert.True(applied.Variation.AppliedToContract);
        Assert.Equal(46_500_000_00, applied.NewContractValueMinorUnits);
        Assert.Equal(ContractAdjustmentSourceType.Variation, applied.Adjustment.SourceType);
        Assert.Equal(OwnerId, applied.Adjustment.ApprovedByOwnerUserId);
    }

    [Fact]
    public void Stale_Proposal_Version_Is_Rejected_On_Owner_Decision()
    {
        var proposed = ProposeReady();

        var stale = VariationService.OwnerApprove(
            Owner(), proposed, expectedProposalVersion: 0, proposed.RowVersion, Now.AddHours(1));

        Assert.False(stale.IsSuccess);
        Assert.Equal(DecisionsVariationsErrorCode.StaleVersion, stale.Error!.Code);
    }

    [Fact]
    public void Stale_RowVersion_Is_Rejected_On_Propose()
    {
        var draft = VariationService.CreateDraft(
            Pm(), ProjectId, "VAR-1", "Title", "Desc", 1000, 1, Now).Value!;

        var stale = VariationService.ProposeToOwner(Pm(), draft, expectedRowVersion: 99, Now);
        Assert.False(stale.IsSuccess);
        Assert.Equal(DecisionsVariationsErrorCode.StaleVersion, stale.Error!.Code);
    }

    [Fact]
    public void Unauthorized_Actor_Cannot_Owner_Approve()
    {
        var proposed = ProposeReady();
        var supervisor = new ActorContext(
            Guid.NewGuid(), ActorRole.SiteSupervisor, OrgId, [ProjectId], false);

        var denied = VariationService.OwnerApprove(
            supervisor, proposed, proposed.ProposalVersion, proposed.RowVersion, Now.AddHours(1));

        Assert.False(denied.IsSuccess);
        Assert.Equal(DecisionsVariationsErrorCode.UnauthorizedApproval, denied.Error!.Code);

        var pmDenied = VariationService.OwnerApprove(
            Pm(), proposed, proposed.ProposalVersion, proposed.RowVersion, Now.AddHours(1));
        Assert.False(pmDenied.IsSuccess);
        Assert.Equal(DecisionsVariationsErrorCode.UnauthorizedApproval, pmDenied.Error!.Code);
    }

    [Fact]
    public void Duplicate_Baseline_Post_Is_Blocked()
    {
        var approved = ApproveReady();
        var first = VariationService.ApplyToBaseline(
            Pm(), approved, AgreementId, 45_000_000_00, [], approved.RowVersion, Now.AddHours(2)).Value!;

        var againByFlag = VariationService.ApplyToBaseline(
            Pm(), first.Variation, AgreementId, first.NewContractValueMinorUnits,
            [first.Adjustment], first.Variation.RowVersion, Now.AddHours(3));

        Assert.False(againByFlag.IsSuccess);
        Assert.Equal(DecisionsVariationsErrorCode.DuplicateBaselinePost, againByFlag.Error!.Code);

        // Ledger uniqueness even if flag were somehow false
        var spoofed = first.Variation with { AppliedToContract = false };
        var againByLedger = VariationService.ApplyToBaseline(
            Pm(), spoofed, AgreementId, first.NewContractValueMinorUnits,
            [first.Adjustment], spoofed.RowVersion, Now.AddHours(4));

        Assert.False(againByLedger.IsSuccess);
        Assert.Equal(DecisionsVariationsErrorCode.DuplicateBaselinePost, againByLedger.Error!.Code);
    }

    [Fact]
    public void Owner_Reject_Requires_Reason_And_Blocks_Baseline()
    {
        var proposed = ProposeReady();

        var missing = VariationService.OwnerReject(
            Owner(), proposed, proposed.ProposalVersion, " ", proposed.RowVersion, Now.AddHours(1));
        Assert.False(missing.IsSuccess);
        Assert.Equal(DecisionsVariationsErrorCode.RejectionReasonRequired, missing.Error!.Code);

        var rejected = VariationService.OwnerReject(
            Owner(), proposed, proposed.ProposalVersion, "Cost too high", proposed.RowVersion, Now.AddHours(1)).Value!;

        Assert.Equal(VariationStatus.Rejected, rejected.Status);

        var apply = VariationService.ApplyToBaseline(
            Pm(), rejected, AgreementId, 45_000_000_00, [], rejected.RowVersion, Now.AddHours(2));
        Assert.False(apply.IsSuccess);
        Assert.Equal(DecisionsVariationsErrorCode.InvalidState, apply.Error!.Code);
    }

    [Fact]
    public void Owner_Can_Initiate_Draft()
    {
        var draft = VariationService.CreateDraft(
            Owner(), ProjectId, "VAR-OWN-1", "Extra bathroom", "Add ensuite",
            800_000_00, 5, Now);

        Assert.True(draft.IsSuccess);
        Assert.Equal(VariationInitiatorRole.ProjectOwner, draft.Value!.InitiatorRole);
    }

    private static VariationRequest ProposeReady()
    {
        var draft = VariationService.CreateDraft(
            Pm(), ProjectId, "VAR-2026-004", "Rooftop Pergola", "Add timber pergola",
            1_500_000_00, 7, Now).Value!;
        return VariationService.ProposeToOwner(Pm(), draft, draft.RowVersion, Now.AddMinutes(1)).Value!;
    }

    private static VariationRequest ApproveReady()
    {
        var proposed = ProposeReady();
        return VariationService.OwnerApprove(
            Owner(), proposed, proposed.ProposalVersion, proposed.RowVersion, Now.AddHours(1)).Value!;
    }

    private static ActorContext Pm() =>
        new(PmId, ActorRole.ContractorPm, OrgId, [ProjectId], false);

    private static ActorContext Owner() =>
        new(OwnerId, ActorRole.ProjectOwner, null, [ProjectId], false);
}
