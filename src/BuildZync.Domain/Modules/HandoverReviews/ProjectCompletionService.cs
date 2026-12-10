using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Finance;
using BuildZync.Domain.Modules.PlanningQuality.Execution;
using BuildZync.Domain.Modules.PlanningQuality.Quality;

namespace BuildZync.Domain.Modules.HandoverReviews;

/// <summary>
/// M8-04 handover → Completed transition with milestone / issue / finance policy gates.
/// No premature COMPLETE. Final handover revision becomes immutable. Audit is append-only.
/// </summary>
public static class ProjectCompletionService
{
    public static HandoverResult<ProjectCompletionResult> CompleteProject(
        ActorContext actor,
        DigitalHandover handoverPackage,
        ProjectCompletionPolicySnapshot policy,
        DateTimeOffset completedAt,
        Guid? completionEventId = null,
        Guid? auditId = null)
    {
        if (policy.ProjectId != handoverPackage.ProjectId)
        {
            return HandoverResult<ProjectCompletionResult>.Fail(
                HandoverErrorCode.ValidationFailed,
                "Policy snapshot project_id must match the handover package.");
        }

        // Either PM or Owner may drive COMPLETE after Owner-accepted handover; both must be assigned.
        if (actor.Role is not (ActorRole.ContractorPm or ActorRole.ProjectOwner))
        {
            return HandoverResult<ProjectCompletionResult>.Fail(
                HandoverErrorCode.ActorNotInScope,
                $"Role {actor.Role} cannot complete the project.");
        }

        if (!actor.IsAssignedTo(handoverPackage.ProjectId))
        {
            return HandoverResult<ProjectCompletionResult>.Fail(
                HandoverErrorCode.ActorNotInScope,
                $"Actor '{actor.UserId}' is not assigned to project '{handoverPackage.ProjectId}'.");
        }

        if (policy.CurrentLifecycleStatus is not (
            ProjectLifecycleStatus.Handover or ProjectLifecycleStatus.Active))
        {
            return HandoverResult<ProjectCompletionResult>.Fail(
                HandoverErrorCode.PrematureComplete,
                $"Cannot COMPLETE from lifecycle {policy.CurrentLifecycleStatus}.");
        }

        if (handoverPackage.Status != HandoverStatus.AcceptedCompleted ||
            handoverPackage.AcceptedByOwnerAt is null ||
            handoverPackage.AcknowledgedByOwnerUserId is null)
        {
            return HandoverResult<ProjectCompletionResult>.Fail(
                HandoverErrorCode.PrematureComplete,
                "Owner-accepted handover package is required before project COMPLETE.");
        }

        if (handoverPackage.IsFinalLocked)
        {
            return HandoverResult<ProjectCompletionResult>.Fail(
                HandoverErrorCode.FinalRevisionImmutable,
                "Project already completed; final handover revision is immutable.");
        }

        var milestones = EnsureMilestonesAccepted(policy.MilestoneStatuses);
        if (!milestones.IsSuccess)
            return Fail(milestones.Error!);

        var issues = EnsureNoOpenIssues(policy.IssueStatuses);
        if (!issues.IsSuccess)
            return Fail(issues.Error!);

        var finance = EnsureFinanceCleared(policy);
        if (!finance.IsSuccess)
            return Fail(finance.Error!);

        var lockedPackage = handoverPackage with
        {
            FinalPaymentCleared = true,
            IsFinalLocked = true,
            RowVersion = handoverPackage.RowVersion + 1
        };

        var completionEvent = new HandoverEvent(
            completionEventId ?? Guid.NewGuid(),
            lockedPackage.Id,
            lockedPackage.ProjectId,
            HandoverEventType.Completed,
            actor.UserId,
            Reason: null,
            EvidenceFileId: null,
            lockedPackage.PackageVersion,
            completedAt);

        var audit = new ProjectCompletionAuditEvent(
            auditId ?? Guid.NewGuid(),
            lockedPackage.ProjectId,
            lockedPackage.Id,
            lockedPackage.PackageVersion,
            actor.UserId,
            policy.CurrentLifecycleStatus,
            ProjectLifecycleStatus.Completed,
            completedAt,
            Summary:
            $"Project COMPLETE after handover v{lockedPackage.PackageVersion}; milestones accepted; issues closed; finance cleared.");

        return HandoverResult<ProjectCompletionResult>.Ok(
            new ProjectCompletionResult(
                ProjectLifecycleStatus.Completed,
                lockedPackage,
                completionEvent,
                audit));
    }

    public static HandoverResult<object> EnsureMilestonesAccepted(
        IReadOnlyList<MilestoneStatus> milestoneStatuses)
    {
        if (milestoneStatuses.Count == 0)
        {
            return HandoverResult<object>.Fail(
                HandoverErrorCode.MilestonesNotAccepted,
                "At least one Accepted milestone is required before COMPLETE.");
        }

        var pending = milestoneStatuses.Count(s => s != MilestoneStatus.CompletedAccepted);
        if (pending > 0)
        {
            return HandoverResult<object>.Fail(
                HandoverErrorCode.MilestonesNotAccepted,
                $"{pending} milestone(s) are not CompletedAccepted.");
        }

        return HandoverResult<object>.Ok(new object());
    }

    public static HandoverResult<object> EnsureNoOpenIssues(
        IReadOnlyList<OwnerIssueStatus> issueStatuses)
    {
        var open = issueStatuses.Count(s =>
            s is OwnerIssueStatus.Flagged or OwnerIssueStatus.Rectifying);

        if (open > 0)
        {
            return HandoverResult<object>.Fail(
                HandoverErrorCode.OpenIssuesRemain,
                $"{open} open Owner issue(s) remain; resolve before COMPLETE.");
        }

        return HandoverResult<object>.Ok(new object());
    }

    public static HandoverResult<object> EnsureFinanceCleared(ProjectCompletionPolicySnapshot policy)
    {
        if (!policy.FinalPaymentCleared)
        {
            return HandoverResult<object>.Fail(
                HandoverErrorCode.FinanceNotCleared,
                "Final payment / retention clearance is required before COMPLETE.");
        }

        var blocking = policy.ClaimStatuses.Count(s => s is
            ClaimStatus.Submitted or
            ClaimStatus.OwnerReview or
            ClaimStatus.Approved or
            ClaimStatus.PartiallyPaid or
            ClaimStatus.Sent or
            ClaimStatus.PartiallyReconciled or
            ClaimStatus.Disputed);

        if (blocking > 0)
        {
            return HandoverResult<object>.Fail(
                HandoverErrorCode.FinanceNotCleared,
                $"{blocking} claim(s) are not Reconciled/Cancelled/Rejected; finance gate failed.");
        }

        return HandoverResult<object>.Ok(new object());
    }

    private static HandoverResult<ProjectCompletionResult> Fail(HandoverError error) =>
        HandoverResult<ProjectCompletionResult>.Fail(error.Code, error.Message);
}
