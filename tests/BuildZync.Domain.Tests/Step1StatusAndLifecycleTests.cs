using BuildZync.Domain.Modules.DecisionsVariations;
using BuildZync.Domain.Modules.Finance;
using BuildZync.Domain.Modules.HandoverReviews;
using BuildZync.Domain.Modules.PlanningQuality.Execution;
using BuildZync.Domain.Modules.PlanningQuality.Quality;
using BuildZync.Domain.Modules.Shared;

namespace BuildZync.Domain.Tests;

public class Step1StatusAndLifecycleTests
{
    [Theory]
    [InlineData("Pending", MilestoneStatus.NotStarted)]
    [InlineData("Planned", MilestoneStatus.NotStarted)]
    [InlineData("CorrectionRequired", MilestoneStatus.InProgress)]
    [InlineData("Reported", MilestoneStatus.UnderReview)]
    [InlineData("Accepted", MilestoneStatus.CompletedAccepted)]
    [InlineData("CompletedAccepted", MilestoneStatus.CompletedAccepted)]
    [InlineData("Delayed", MilestoneStatus.Delayed)]
    public void ParseMilestoneStatus_maps_legacy_operations_and_domain_strings(string raw, MilestoneStatus expected)
    {
        Assert.Equal(expected, ExecutionStatusNormalizer.ParseMilestoneStatus(raw));
    }

    [Theory]
    [InlineData("ReportedComplete", ProjectTaskStatus.ReadyForInspection)]
    [InlineData("Published", ProjectTaskStatus.ReadyForInspection)]
    [InlineData("ReinspectionRequired", ProjectTaskStatus.ReadyForInspection)]
    [InlineData("Accepted", ProjectTaskStatus.Completed)]
    [InlineData("FlaggedIssue", ProjectTaskStatus.Blocked)]
    [InlineData("ReturnedForCorrection", ProjectTaskStatus.Blocked)]
    public void ParseProjectTaskStatus_prevents_silent_not_started_reset(string raw, ProjectTaskStatus expected)
    {
        Assert.Equal(expected, ExecutionStatusNormalizer.ParseProjectTaskStatus(raw));
    }

    [Theory]
    [InlineData("Open", OwnerIssueStatus.Flagged)]
    [InlineData("Flagged", OwnerIssueStatus.Flagged)]
    [InlineData("Rectified", OwnerIssueStatus.Rectifying)]
    [InlineData("Accepted", OwnerIssueStatus.Resolved)]
    public void ParseOwnerIssueStatus_maps_flutter_and_ops_labels(string raw, OwnerIssueStatus expected)
    {
        Assert.Equal(expected, ExecutionStatusNormalizer.ParseOwnerIssueStatus(raw));
    }

    [Theory]
    [InlineData("Pending", PmVerificationStatus.PendingPm)]
    [InlineData("PendingPM", PmVerificationStatus.PendingPm)]
    [InlineData("Verified", PmVerificationStatus.VerifiedReceived)]
    [InlineData("VerifiedReceived", PmVerificationStatus.VerifiedReceived)]
    [InlineData("Disputed", PmVerificationStatus.Disputed)]
    public void ParsePmVerificationStatus_unifies_ops_and_domain_payment_states(string raw, PmVerificationStatus expected)
    {
        Assert.Equal(expected, ExecutionStatusNormalizer.ParsePmVerificationStatus(raw));
    }

    [Theory]
    [InlineData("Draft", null, true, false)]
    [InlineData("Tendering", null, true, false)]
    [InlineData("AGREEMENT_PENDING", null, true, false)]
    [InlineData("OnHold", null, true, false)]
    [InlineData("COMPLETED", null, true, false)]
    [InlineData("Active", "Suspended", true, false)]
    [InlineData("ACTIVE", "Active", true, true)]
    [InlineData("HANDOVER", "Active", true, true)]
    [InlineData("HANDOVER", "Active", false, false)]
    public void EvaluateExecutionMutation_enforces_project_lifecycle_and_org_status(
        string projectStatus,
        string? orgAccountStatus,
        bool allowDuringHandover,
        bool expectedAllowed)
    {
        var (allowed, _) = ExecutionStatusNormalizer.EvaluateExecutionMutation(projectStatus, orgAccountStatus, allowDuringHandover);
        Assert.Equal(expectedAllowed, allowed);
    }

    [Theory]
    [InlineData("Proposed", VariationStatus.Draft)]
    [InlineData("ClarificationRequested", VariationStatus.Draft)]
    [InlineData("Submitted", VariationStatus.PendingReview)]
    [InlineData("Withdrawn", VariationStatus.Cancelled)]
    [InlineData("Approved", VariationStatus.Approved)]
    public void ParseVariationStatus_maps_owner_and_contractor_states(string raw, VariationStatus expected)
    {
        Assert.Equal(expected, ExecutionStatusNormalizer.ParseVariationStatus(raw));
    }

    [Theory]
    [InlineData("Submitted", HandoverStatus.SubmittedToOwner)]
    [InlineData("Published", HandoverStatus.SubmittedToOwner)]
    [InlineData("Returned", HandoverStatus.ReturnedForRectification)]
    [InlineData("Accepted", HandoverStatus.AcceptedCompleted)]
    public void ParseHandoverStatus_maps_handover_states(string raw, HandoverStatus expected)
    {
        Assert.Equal(expected, ExecutionStatusNormalizer.ParseHandoverStatus(raw));
    }

    [Theory]
    [InlineData("PaidByOwner", ClaimStatus.Sent)]
    [InlineData("PaymentSent", ClaimStatus.Sent)]
    [InlineData("PaidAcknowledged", ClaimStatus.Reconciled)]
    [InlineData("Settled", ClaimStatus.Reconciled)]
    [InlineData("Approved", ClaimStatus.Approved)]
    public void ParseClaimStatus_maps_ops_and_domain_claim_states(string raw, ClaimStatus expected)
    {
        Assert.Equal(expected, ExecutionStatusNormalizer.ParseClaimStatus(raw));
    }
}
