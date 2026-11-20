namespace BuildZync.Domain.Modules.Tender;

public class Quotation
{
    public required string Id { get; set; }

    public required string TenderInvitationId { get; set; }

    public required string ProjectId { get; set; }

    public required string OrgId { get; set; }

    public required string SubmittedByUserId { get; set; }

    public required string QuotationRefNo { get; set; }

    public long TotalBidMinorUnits { get; set; }

    public int ProposedDurationMonths { get; set; }

    public required string PaymentTermsText { get; set; }

    public int ValidityDays { get; set; } = 30;

    public required string Status { get; set; }

    public string? BoqFileUrl { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public int VersionNo { get; set; } = 1;

    public string? SupersedesQuotationId { get; set; }

    public DateOnly ProposedStartDate { get; set; }

    public DateOnly EstimatedCompletionDate { get; set; }

    public DateTimeOffset? SubmittedAt { get; set; }

    public long RowVersion { get; set; } = 1L;
}
