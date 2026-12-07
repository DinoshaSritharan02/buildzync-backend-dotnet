using BuildZync.Domain.Modules.DecisionsVariations;
using BuildZync.Domain.Modules.Finance;
using BuildZync.Domain.Modules.HandoverReviews;
using BuildZync.Domain.Modules.PlanningQuality.Execution;
using BuildZync.Domain.Modules.PlanningQuality.Quality;

namespace BuildZync.Domain.Modules.Shared;

/// <summary>
/// Single canonical vocabulary adapter across BuildZync Operations endpoints and Domain aggregates.
/// Eliminates silent status resets and split-brain string mismatches across Project, Task, Milestone,
/// Issue, Variation, Claim, Payment, and Handover states.
/// </summary>
public static class ExecutionStatusNormalizer
{
    public static bool IsProjectPreActivation(string? status)
    {
        var s = (status ?? string.Empty).Trim().ToUpperInvariant();
        return s is "DRAFT" or "TENDERING" or "AGREEMENT" or "AGREEMENTPENDING" or "AGREEMENT_PENDING" or "CANCELLED";
    }

    public static bool IsProjectActive(string? status) =>
        string.Equals((status ?? string.Empty).Trim(), "ACTIVE", StringComparison.OrdinalIgnoreCase);

    public static bool IsProjectHandover(string? status) =>
        (status ?? string.Empty).Trim().ToUpperInvariant() is "HANDOVER" or "HANDOVERPENDING" or "HANDOVERREADY";

    public static bool IsProjectOnHold(string? status) =>
        (status ?? string.Empty).Trim().ToUpperInvariant() is "ONHOLD" or "ON_HOLD" or "SUSPENDED";

    public static bool IsProjectClosed(string? status) =>
        (status ?? string.Empty).Trim().ToUpperInvariant() is "COMPLETED" or "ARCHIVED";

    public static (bool Allowed, string? Reason) EvaluateExecutionMutation(
        string? projectStatus,
        string? contractorOrgAccountStatus = null,
        bool allowDuringHandover = true)
    {
        if (string.Equals((contractorOrgAccountStatus ?? string.Empty).Trim(), "Suspended", StringComparison.OrdinalIgnoreCase))
        {
            return (false, "Contractor organisation account is currently suspended.");
        }

        if (IsProjectClosed(projectStatus))
        {
            return (false, "Completed or archived projects are read-only.");
        }

        if (IsProjectOnHold(projectStatus))
        {
            return (false, "Project is currently On Hold; execution mutations are suspended until resumed.");
        }

        if (IsProjectPreActivation(projectStatus))
        {
            return (false, "Project has not been activated yet.");
        }

        if (!allowDuringHandover && IsProjectHandover(projectStatus))
        {
            return (false, "Operation is blocked while project is in handover.");
        }

        return (true, null);
    }

    public static MilestoneStatus ParseMilestoneStatus(string? raw)
    {
        if (Enum.TryParse<MilestoneStatus>(raw, ignoreCase: true, out var parsed))
        {
            return parsed;
        }

        return (raw ?? string.Empty).Trim().ToUpperInvariant() switch
        {
            "PENDING" or "PLANNED" => MilestoneStatus.NotStarted,
            "IN_PROGRESS" or "WORKING" or "CORRECTIONREQUIRED" => MilestoneStatus.InProgress,
            "REPORTED" or "SUBMITTED" => MilestoneStatus.UnderReview,
            "ACCEPTED" or "COMPLETED" or "QUALITYACCEPTED" => MilestoneStatus.CompletedAccepted,
            "DELAYED" => MilestoneStatus.Delayed,
            _ => MilestoneStatus.NotStarted
        };
    }

    public static ProjectTaskStatus ParseProjectTaskStatus(string? raw)
    {
        if (Enum.TryParse<ProjectTaskStatus>(raw, ignoreCase: true, out var parsed))
        {
            return parsed;
        }

        return (raw ?? string.Empty).Trim().ToUpperInvariant() switch
        {
            "PENDING" or "PLANNED" => ProjectTaskStatus.NotStarted,
            "IN_PROGRESS" => ProjectTaskStatus.InProgress,
            "REPORTEDCOMPLETE" or "COMPLETEDWAITINGPMREVIEW" or "COMPLETEDAWAITINGPMREVIEW" or "PUBLISHED" or "REINSPECTIONREQUIRED" => ProjectTaskStatus.ReadyForInspection,
            "ACCEPTED" => ProjectTaskStatus.Completed,
            "FLAGGEDISSUE" or "RETURNEDFORCORRECTION" => ProjectTaskStatus.Blocked,
            _ => ProjectTaskStatus.NotStarted
        };
    }

    public static OwnerIssueStatus ParseOwnerIssueStatus(string? raw)
    {
        if (Enum.TryParse<OwnerIssueStatus>(raw, ignoreCase: true, out var parsed))
        {
            return parsed;
        }

        return (raw ?? string.Empty).Trim().ToUpperInvariant() switch
        {
            "OPEN" or "FLAGGEDISSUE" => OwnerIssueStatus.Flagged,
            "RECTIFIED" => OwnerIssueStatus.Rectifying,
            "ACCEPTED" => OwnerIssueStatus.Resolved,
            _ => OwnerIssueStatus.None
        };
    }

    public static PmVerificationStatus ParsePmVerificationStatus(string? raw)
    {
        if (Enum.TryParse<PmVerificationStatus>(raw, ignoreCase: true, out var parsed))
        {
            return parsed;
        }

        return (raw ?? string.Empty).Trim().ToUpperInvariant() switch
        {
            "PENDING" => PmVerificationStatus.PendingPm,
            "VERIFIED" => PmVerificationStatus.VerifiedReceived,
            "DISPUTED" => PmVerificationStatus.Disputed,
            _ => PmVerificationStatus.PendingPm
        };
    }

    public static bool IsPaymentVerified(string? raw) =>
        ParsePmVerificationStatus(raw) == PmVerificationStatus.VerifiedReceived;

    public static VariationStatus ParseVariationStatus(string? raw)
    {
        if (Enum.TryParse<VariationStatus>(raw, ignoreCase: true, out var parsed))
        {
            return parsed;
        }

        return (raw ?? string.Empty).Trim().ToUpperInvariant() switch
        {
            "PROPOSED" or "CLARIFICATIONREQUESTED" or "RETURNED" or "REVISIONREQUESTED" => VariationStatus.Draft,
            "SUBMITTED" or "ASSESSED" => VariationStatus.PendingReview,
            "WITHDRAWN" => VariationStatus.Cancelled,
            _ => VariationStatus.Draft
        };
    }

    public static HandoverStatus ParseHandoverStatus(string? raw)
    {
        if (Enum.TryParse<HandoverStatus>(raw, ignoreCase: true, out var parsed))
        {
            return parsed;
        }

        return (raw ?? string.Empty).Trim().ToUpperInvariant() switch
        {
            "SUBMITTED" or "PUBLISHED" => HandoverStatus.SubmittedToOwner,
            "RETURNED" => HandoverStatus.ReturnedForRectification,
            "ACCEPTED" or "ACKNOWLEDGED" => HandoverStatus.AcceptedCompleted,
            _ => HandoverStatus.Draft
        };
    }

    public static ClaimStatus ParseClaimStatus(string? raw)
    {
        if (Enum.TryParse<ClaimStatus>(raw, ignoreCase: true, out var parsed))
        {
            return parsed;
        }

        return (raw ?? string.Empty).Trim().ToUpperInvariant() switch
        {
            "CLARIFICATIONREQUESTED" => ClaimStatus.Submitted,
            "PAIDBYOWNER" or "PAYMENTSENT" => ClaimStatus.Sent,
            "PAIDACKNOWLEDGED" or "SETTLED" => ClaimStatus.Reconciled,
            _ => ClaimStatus.Draft
        };
    }
}
