namespace BuildZync.Domain.Modules.Communications;

/// <summary>Outbox / delivery attempt status (aligned with T83).</summary>
public enum NotificationOutboxStatus
{
    Queued = 0,
    Sent = 1,
    Delivered = 2,
    Failed = 3,
    Retrying = 4
}
