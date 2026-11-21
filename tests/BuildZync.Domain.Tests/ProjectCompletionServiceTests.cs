using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Finance;
using BuildZync.Domain.Modules.HandoverReviews;
using BuildZync.Domain.Modules.PlanningQuality.Execution;
using BuildZync.Domain.Modules.PlanningQuality.Quality;

namespace BuildZync.Domain.Tests;

/// <summary>
/// M8-04 — handover → Completed with milestone/issue/finance gates.
/// Acceptance: no premature COMPLETE; immutable final revision; audit.
/// </summary>
public class ProjectCompletionServiceTests
{
    private static readonly Guid ProjectId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid PmId = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid OwnerId = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid OrgId = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    [Fact]
    public void Completes_When_All_Gates_Pass_And_Locks_Final_Revision()
    {
        var accepted = AcceptedHandover();
        var policy = ReadyPolicy();

        var result = ProjectCompletionService.CompleteProject(
            Pm(), accepted, policy, Now.AddHours(5)).Value!;

        Assert.Equal(ProjectLifecycleStatus.Completed, result.LifecycleStatus);
        Assert.True(result.FinalHandoverPackage.IsFinalLocked);
        Assert.True(result.FinalHandoverPackage.FinalPaymentCleared);
        Assert.Equal(HandoverEventType.Completed, result.CompletionEvent.EventType);
        Assert.Equal(ProjectLifecycleStatus.Handover, result.Audit.FromStatus);
        Assert.Equal(ProjectLifecycleStatus.Completed, result.Audit.ToStatus);
        Assert.Contains("COMPLETE", result.Audit.Summary, StringComparison.Ordinal);

        var mutate = HandoverService.OpenCorrectionRevision(
            Pm(),
            accepted with
            {
                Status = HandoverStatus.ReturnedForRectification,
                IsFinalLocked = true
            },
            Now.AddHours(6));

        Assert.False(mutate.IsSuccess);
        Assert.Equal(HandoverErrorCode.FinalRevisionImmutable, mutate.Error!.Code);
    }

    [Fact]
    public void Premature_Complete_Without_Owner_Accepted_Handover_Is_Rejected()
    {
        var draft = HandoverService.CreateDraft(Pm(), ProjectId, Now).Value!;
        var result = ProjectCompletionService.CompleteProject(Pm(), draft, ReadyPolicy(), Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(HandoverErrorCode.PrematureComplete, result.Error!.Code);
    }

    [Fact]
    public void Premature_Complete_From_Tendering_Is_Rejected()
    {
        var accepted = AcceptedHandover();
        var policy = ReadyPolicy() with { CurrentLifecycleStatus = ProjectLifecycleStatus.Tendering };

        var result = ProjectCompletionService.CompleteProject(Pm(), accepted, policy, Now);
        Assert.False(result.IsSuccess);
        Assert.Equal(HandoverErrorCode.PrematureComplete, result.Error!.Code);
    }

    [Fact]
    public void Milestones_Not_Accepted_Block_Complete()
    {
        var accepted = AcceptedHandover();
        var policy = ReadyPolicy() with
        {
            MilestoneStatuses = [MilestoneStatus.CompletedAccepted, MilestoneStatus.InProgress]
        };

        var result = ProjectCompletionService.CompleteProject(Pm(), accepted, policy, Now);
        Assert.False(result.IsSuccess);
        Assert.Equal(HandoverErrorCode.MilestonesNotAccepted, result.Error!.Code);
    }

    [Fact]
    public void Open_Issues_Block_Complete()
    {
        var accepted = AcceptedHandover();
        var policy = ReadyPolicy() with
        {
            IssueStatuses = [OwnerIssueStatus.None, OwnerIssueStatus.Flagged]
        };

        var result = ProjectCompletionService.CompleteProject(Pm(), accepted, policy, Now);
        Assert.False(result.IsSuccess);
        Assert.Equal(HandoverErrorCode.OpenIssuesRemain, result.Error!.Code);
    }

    [Fact]
    public void Finance_Not_Cleared_Blocks_Complete()
    {
        var accepted = AcceptedHandover();
        var uncleared = ReadyPolicy() with { FinalPaymentCleared = false };
        var unpaid = ProjectCompletionService.CompleteProject(Pm(), accepted, uncleared, Now);
        Assert.False(unpaid.IsSuccess);
        Assert.Equal(HandoverErrorCode.FinanceNotCleared, unpaid.Error!.Code);

        var openClaim = ReadyPolicy() with
        {
            ClaimStatuses = [ClaimStatus.Reconciled, ClaimStatus.Approved]
        };
        var blocked = ProjectCompletionService.CompleteProject(Pm(), accepted, openClaim, Now);
        Assert.False(blocked.IsSuccess);
        Assert.Equal(HandoverErrorCode.FinanceNotCleared, blocked.Error!.Code);
    }

    [Fact]
    public void Second_Complete_On_Locked_Package_Is_Rejected()
    {
        var accepted = AcceptedHandover();
        var first = ProjectCompletionService.CompleteProject(
            Owner(), accepted, ReadyPolicy(), Now.AddHours(1)).Value!;

        var second = ProjectCompletionService.CompleteProject(
            Owner(), first.FinalHandoverPackage, ReadyPolicy(), Now.AddHours(2));

        Assert.False(second.IsSuccess);
        Assert.Equal(HandoverErrorCode.FinalRevisionImmutable, second.Error!.Code);
    }

    private static DigitalHandover AcceptedHandover()
    {
        var draft = HandoverService.CreateDraft(Pm(), ProjectId, Now).Value!;
        var withCert = HandoverService.AttachPrivateDocument(
            Pm(), draft, "CompletionCertificate", "org/proj/h/cert.pdf", "application/pdf", 1000).Value!;
        var withDocs = HandoverService.AttachPrivateDocument(
            Pm(), withCert, "WarrantyPack", "org/proj/h/warranty.pdf", "application/pdf", 2000).Value!;

        var checklisted = withDocs;
        foreach (var code in HandoverService.DefaultChecklistCodes)
            checklisted = HandoverService.CompleteChecklistItem(Pm(), checklisted, code, Now).Value!;

        var published = HandoverService.PublishToOwner(Pm(), checklisted, Now.AddHours(1)).Value!;
        return HandoverService.OwnerAcknowledge(Owner(), published.Package, Now.AddHours(2)).Value!.Package;
    }

    private static ProjectCompletionPolicySnapshot ReadyPolicy() =>
        new(
            ProjectId,
            ProjectLifecycleStatus.Handover,
            MilestoneStatuses: [MilestoneStatus.CompletedAccepted, MilestoneStatus.CompletedAccepted],
            IssueStatuses: [OwnerIssueStatus.None, OwnerIssueStatus.Resolved],
            ClaimStatuses: [ClaimStatus.Reconciled, ClaimStatus.Cancelled],
            FinalPaymentCleared: true);

    private static ActorContext Pm() =>
        new(PmId, ActorRole.ContractorPm, OrgId, [ProjectId], false);

    private static ActorContext Owner() =>
        new(OwnerId, ActorRole.ProjectOwner, null, [ProjectId], false);
}
