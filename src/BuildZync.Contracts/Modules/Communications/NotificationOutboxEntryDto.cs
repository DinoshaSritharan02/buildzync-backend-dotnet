namespace BuildZync.Contracts.Modules.Communications;

/// <summary>Notification outbox row (M6-16). Duplicate retries for same idempotency key are safe.</summary>
public sealed record NotificationOutboxEntryDto(
    Guid EntryId,
    Guid ProjectId,
    Guid ThreadId,
    Guid MessageId,
    Guid RecipientUserId,
    string Channel,
    string Status,
    int AttemptNo,
    string? LastErrorCode,
    DateTimeOffset QueuedAtUtc,
    DateTimeOffset? NextRetryAtUtc);
