namespace BuildZync.Domain.Modules.Administration;

public class NotificationDeliveryAttempt
{
    public required string Id { get; set; }

    public required string NotificationId { get; set; }

    public required string Channel { get; set; }

    public int AttemptNo { get; set; }

    public required string Status { get; set; }

    public string? ProviderMessageId { get; set; }

    public string? LastErrorCode { get; set; }

    public DateTimeOffset AttemptedAt { get; set; }

    public DateTimeOffset? NextRetryAt { get; set; }
}
