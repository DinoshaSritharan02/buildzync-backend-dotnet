namespace BuildZync.Domain.Modules.Procurement;

public class VendorQuoteRecord
{
    public required string Id { get; set; }

    public required string OrgId { get; set; }

    public required string ProjectId { get; set; }

    public required string VendorId { get; set; }

    public string? MaterialRequestId { get; set; }

    public long? QuotedTotalMinorUnits { get; set; }

    public string? FileAssetId { get; set; }

    public required string RecordedByPmUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
