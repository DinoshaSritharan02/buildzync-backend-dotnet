using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.HandoverReviews;

/// <summary>Immutable audit for handover → Completed transition (M8-04).</summary>
public sealed record ProjectCompletionAuditEvent(
    Guid Id,
    Guid ProjectId,
    Guid HandoverId,
    int FinalPackageVersion,
    Guid ActorUserId,
    ProjectLifecycleStatus FromStatus,
    ProjectLifecycleStatus ToStatus,
    DateTimeOffset OccurredAt,
    string Summary);
