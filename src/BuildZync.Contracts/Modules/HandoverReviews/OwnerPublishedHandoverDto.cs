namespace BuildZync.Contracts.Modules.HandoverReviews;

/// <summary>
/// Owner published-only handover projection (M8-01).
/// Draft/returned packages never appear; private ObjectKeys are never included.
/// </summary>
public sealed record OwnerPublishedHandoverDto(
    Guid HandoverId,
    Guid ProjectId,
    string Status,
    int PackageVersion,
    DateTimeOffset PublishedAt,
    IReadOnlyList<string> CompletedChecklistCodes,
    bool HasCompletionCertificate,
    bool HasWarrantyPack,
    DateTimeOffset? AcknowledgedAt);
