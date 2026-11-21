namespace BuildZync.Domain.Modules.Communications;

/// <summary>
/// M6-16 notification outbox retries — duplicate retries for the same idempotency key are safe.
/// </summary>
public static class NotificationOutboxService
{
    public static CommunicationsResult<NotificationOutboxEntry> Enqueue(
        Guid projectId,
        Guid threadId,
        Guid messageId,
        Guid recipientUserId,
        NotificationChannel channel,
        DateTimeOffset queuedAt,
        IReadOnlyList<NotificationOutboxEntry> existing,
        Guid? entryId = null)
    {
        var key = $"{messageId:N}:{recipientUserId:N}:{channel}";
        var duplicate = existing.FirstOrDefault(e =>
            string.Equals(e.IdempotencyKey, key, StringComparison.Ordinal));

        if (duplicate is not null)
        {
            return CommunicationsResult<NotificationOutboxEntry>.Fail(
                CommunicationsErrorCode.DuplicateOutbox,
                $"Outbox entry already exists for idempotency key '{key}'.");
        }

        return CommunicationsResult<NotificationOutboxEntry>.Ok(
            new NotificationOutboxEntry(
                entryId ?? Guid.NewGuid(),
                projectId,
                threadId,
                messageId,
                recipientUserId,
                channel,
                key,
                NotificationOutboxStatus.Queued,
                AttemptNo: 0,
                LastErrorCode: null,
                queuedAt,
                LastAttemptedAt: null,
                NextRetryAt: null));
    }

    /// <summary>
    /// Retry delivery. If already Sent/Delivered for the same key, returns the existing entry (idempotent).
    /// </summary>
    public static CommunicationsResult<NotificationOutboxEntry> RetryOrAcknowledge(
        NotificationOutboxEntry entry,
        bool deliverySucceeded,
        DateTimeOffset attemptedAt,
        string? errorCode = null,
        TimeSpan? retryDelay = null)
    {
        if (entry.Status is NotificationOutboxStatus.Sent or NotificationOutboxStatus.Delivered)
        {
            // Duplicate retry after success — no second send
            return CommunicationsResult<NotificationOutboxEntry>.Ok(entry);
        }

        if (deliverySucceeded)
        {
            return CommunicationsResult<NotificationOutboxEntry>.Ok(entry with
            {
                Status = NotificationOutboxStatus.Delivered,
                AttemptNo = entry.AttemptNo + 1,
                LastErrorCode = null,
                LastAttemptedAt = attemptedAt,
                NextRetryAt = null
            });
        }

        return CommunicationsResult<NotificationOutboxEntry>.Ok(entry with
        {
            Status = NotificationOutboxStatus.Retrying,
            AttemptNo = entry.AttemptNo + 1,
            LastErrorCode = errorCode ?? "DELIVERY_FAILED",
            LastAttemptedAt = attemptedAt,
            NextRetryAt = attemptedAt.Add(retryDelay ?? TimeSpan.FromMinutes(1))
        });
    }
}
