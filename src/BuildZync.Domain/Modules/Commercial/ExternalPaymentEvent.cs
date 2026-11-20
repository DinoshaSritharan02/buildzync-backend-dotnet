namespace BuildZync.Domain.Modules.Commercial;

public class ExternalPaymentEvent
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public string? ClaimId { get; set; }

    public string? PaymentRecordId { get; set; }

    public required string ActorUserId { get; set; }

    public required string ActorRole { get; set; }

    public required string EventType { get; set; }

    public long AmountMinorUnits { get; set; }

    public DateTimeOffset OccurredAt { get; set; }
}
