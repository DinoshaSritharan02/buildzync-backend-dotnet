namespace BuildZync.Domain.Modules.Tender;

/// <summary>
/// Transactional outbox record written atomically alongside Project ACTIVE transition
/// after mutual same-version Agreement confirmation.
/// </summary>
public class ProjectActivationOutboxEvent
{
    public required string Id { get; set; }

    public required string EventId { get; set; }

    public int SchemaVersion { get; set; } = 1;

    public required string ProjectId { get; set; }

    public required string AgreementId { get; set; }

    public int AgreementVersion { get; set; }

    public required string QuotationId { get; set; }

    public int QuotationVersion { get; set; }

    public required string PayloadJson { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    public int DeliveryAttempts { get; set; } = 0;
}
