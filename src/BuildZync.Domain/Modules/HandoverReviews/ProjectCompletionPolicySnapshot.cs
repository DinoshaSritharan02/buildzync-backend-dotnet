using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Finance;
using BuildZync.Domain.Modules.PlanningQuality.Execution;
using BuildZync.Domain.Modules.PlanningQuality.Quality;

namespace BuildZync.Domain.Modules.HandoverReviews;

/// <summary>
/// Read-model inputs for M8-04 COMPLETE policy (Auth-independent).
/// </summary>
public sealed record ProjectCompletionPolicySnapshot(
    Guid ProjectId,
    ProjectLifecycleStatus CurrentLifecycleStatus,
    IReadOnlyList<MilestoneStatus> MilestoneStatuses,
    IReadOnlyList<OwnerIssueStatus> IssueStatuses,
    IReadOnlyList<ClaimStatus> ClaimStatuses,
    bool FinalPaymentCleared);
