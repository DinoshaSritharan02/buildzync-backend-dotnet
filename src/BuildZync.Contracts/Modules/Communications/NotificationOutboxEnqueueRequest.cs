namespace BuildZync.Contracts.Modules.Communications;

/// <summary>Enqueue a notification outbox row (idempotent on message+recipient+channel).</summary>
public sealed record NotificationOutboxEnqueueRequest(
    Guid ThreadId,
    Guid MessageId,
    Guid RecipientUserId,
    string Channel);
