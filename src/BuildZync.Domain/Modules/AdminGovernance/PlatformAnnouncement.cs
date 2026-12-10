namespace BuildZync.Domain.Modules.AdminGovernance;

/// <summary>
/// Platform announcement (M7-05). Not a tender/agreement decision.
/// Payload + audience freeze after publication (<see cref="IsPayloadImmutable"/>).
/// </summary>
public sealed record PlatformAnnouncement(
    Guid Id,
    string Title,
    string Body,
    AnnouncementAudienceScope Audience,
    AnnouncementStatus Status,
    int PayloadVersion,
    bool IsPayloadImmutable,
    Guid CreatedByUserId,
    DateTimeOffset CreatedAt,
    Guid? ValidatedByUserId,
    DateTimeOffset? ValidatedAt,
    Guid? PublishedByUserId,
    DateTimeOffset? PublishedAt,
    Guid? ModeratedByUserId,
    DateTimeOffset? ModeratedAt,
    string? ModerationReason);
