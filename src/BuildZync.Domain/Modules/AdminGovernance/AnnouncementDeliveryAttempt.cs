namespace BuildZync.Domain.Modules.AdminGovernance;

/// <summary>
/// Delivery attempt for a published announcement payload version.
/// IdempotencyKey prevents double-broadcast on retry.
/// </summary>
public sealed record AnnouncementDeliveryAttempt(
    Guid Id,
    Guid AnnouncementId,
    int PayloadVersion,
    AnnouncementDeliveryChannel Channel,
    string IdempotencyKey,
    AnnouncementDeliveryStatus Status,
    int AttemptNo,
    string? LastErrorCode,
    DateTimeOffset QueuedAt,
    DateTimeOffset? LastAttemptedAt,
    DateTimeOffset? NextRetryAt);
