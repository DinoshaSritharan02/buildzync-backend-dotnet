namespace BuildZync.Domain.Modules.Commercial;

public class UnforeseenWorkEvent
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public string? TaskId { get; set; }

    public required string ReportedByUserId { get; set; }

    public required string Title { get; set; }

    public long? ImpactEstimateMinorUnits { get; set; }

    public string OwnerAckStatus { get; set; } = "Pending";

    public string? LinkedVariationId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
