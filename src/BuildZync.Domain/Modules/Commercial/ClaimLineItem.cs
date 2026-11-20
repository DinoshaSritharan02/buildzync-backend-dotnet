namespace BuildZync.Domain.Modules.Commercial;

public class ClaimLineItem
{
    public required string Id { get; set; }

    public required string ClaimId { get; set; }

    public required string SourceType { get; set; }

    public string? SourceId { get; set; }

    public required string Description { get; set; }

    public long AmountMinorUnits { get; set; }

    public required string Category { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
