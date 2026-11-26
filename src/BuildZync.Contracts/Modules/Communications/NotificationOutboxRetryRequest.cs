namespace BuildZync.Contracts.Modules.Communications;

/// <summary>Retry or acknowledge a queued/retrying outbox entry (idempotent after Sent/Delivered).</summary>
public sealed record NotificationOutboxRetryRequest(
    bool DeliverySucceeded,
    string? ErrorCode = null);
