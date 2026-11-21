namespace BuildZync.Contracts.Modules.HandoverReviews;

/// <summary>Project COMPLETE summary (M8-04). Final handover revision is immutable.</summary>
public sealed record ProjectCompletionSummaryDto(
    Guid ProjectId,
    Guid HandoverId,
    int FinalPackageVersion,
    string LifecycleStatus,
    DateTimeOffset CompletedAt,
    string AuditSummary);
