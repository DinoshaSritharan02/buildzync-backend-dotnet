namespace BuildZync.Domain.Modules.Commercial;

public class PaymentAllocation
{
    public required string Id { get; set; }

    public required string PaymentEventId { get; set; }

    public required string ClaimId { get; set; }

    public long AllocatedAmountMinorUnits { get; set; }

    public required string AllocatedByUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
