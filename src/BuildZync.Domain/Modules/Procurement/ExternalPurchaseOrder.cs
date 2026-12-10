namespace BuildZync.Domain.Modules.Procurement;

public class ExternalPurchaseOrder
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public required string OrgId { get; set; }

    public required string VendorId { get; set; }

    public required string PoNumber { get; set; }

    public required string MaterialRequestId { get; set; }

    public string? MilestoneId { get; set; }

    public string? LinkedVariationId { get; set; }

    public string PaymentStatus { get; set; } = "PendingDisbursement";

    public string? ExpenseId { get; set; }

    public DateTimeOffset? PaidAt { get; set; }

    public required string Items { get; set; }

    public long TotalAmountMinorUnits { get; set; }

    public string Currency { get; set; } = "LKR";

    public required string Status { get; set; }

    public DateOnly ExpectedDeliveryDate { get; set; }

    public required string IssuedByUserId { get; set; }

    public DateTimeOffset IssuedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public long RowVersion { get; set; } = 1L;
}
