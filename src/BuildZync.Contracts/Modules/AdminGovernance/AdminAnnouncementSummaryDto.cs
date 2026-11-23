namespace BuildZync.Contracts.Modules.AdminGovernance;

/// <summary>
/// Admin announcement summary (M7-05). Platform notice metadata only —
/// no tender/agreement authority and no private project commercial fields.
/// </summary>
public sealed record AdminAnnouncementSummaryDto(
    Guid AnnouncementId,
    string Title,
    string Audience,
    string Status,
    int PayloadVersion,
    bool IsPayloadImmutable,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? PublishedAtUtc);
