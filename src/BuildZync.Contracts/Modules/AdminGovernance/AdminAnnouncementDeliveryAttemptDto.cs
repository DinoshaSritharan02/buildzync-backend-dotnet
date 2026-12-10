namespace BuildZync.Contracts.Modules.AdminGovernance;

/// <summary>Announcement delivery attempt row (M7-05). Idempotency key prevents double-broadcast.</summary>
public sealed record AdminAnnouncementDeliveryAttemptDto(
    Guid AttemptId,
    Guid AnnouncementId,
    int PayloadVersion,
    string Channel,
    string IdempotencyKey,
    string Status,
    int AttemptNo,
    string? LastErrorCode,
    DateTimeOffset QueuedAtUtc,
    DateTimeOffset? LastAttemptedAtUtc,
    DateTimeOffset? NextRetryAtUtc);
