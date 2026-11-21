namespace BuildZync.Domain.Modules.Communications;

/// <summary>
/// Notification outbox entry for chat fan-out (M6-16).
/// IdempotencyKey makes duplicate retries safe.
/// </summary>
public sealed record NotificationOutboxEntry(
    Guid Id,
    Guid ProjectId,
    Guid ThreadId,
    Guid MessageId,
    Guid RecipientUserId,
    NotificationChannel Channel,
    string IdempotencyKey,
    NotificationOutboxStatus Status,
    int AttemptNo,
    string? LastErrorCode,
    DateTimeOffset QueuedAt,
    DateTimeOffset? LastAttemptedAt,
    DateTimeOffset? NextRetryAt);
