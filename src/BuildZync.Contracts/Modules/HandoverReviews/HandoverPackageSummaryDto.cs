namespace BuildZync.Contracts.Modules.HandoverReviews;

/// <summary>Handover package summary (M8-01). Upload alone does not publish or complete a project.</summary>
public sealed record HandoverPackageSummaryDto(
    Guid HandoverId,
    Guid ProjectId,
    string Status,
    int Version,
    bool PublishedToOwner);
