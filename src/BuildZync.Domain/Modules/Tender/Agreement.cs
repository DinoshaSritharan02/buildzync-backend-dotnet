namespace BuildZync.Domain.Modules.Tender;

public class Agreement
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public required string QuotationId { get; set; }

    public required string OrgId { get; set; }

    public required string OwnerUserId { get; set; }

    public required string ContractRefNo { get; set; }

    public long AgreedContractSumMinorUnits { get; set; }

    public decimal RetentionPct { get; set; } = 5.00m;

    public int DefectLiabilityMonths { get; set; } = 12;

    public bool OwnerSigned { get; set; } = false;

    public DateTimeOffset? OwnerSignedAt { get; set; }

    public bool ContractorSigned { get; set; } = false;

    public DateTimeOffset? ContractorSignedAt { get; set; }

    public required string ContractDocumentUrl { get; set; }

    public required string Status { get; set; }

    public DateTimeOffset? ActivatedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public int AgreementVersion { get; set; } = 1;

    public int QuotationVersion { get; set; } = 1;

    public string? OwnerConfirmedByUserId { get; set; }

    public string? ContractorConfirmedByUserId { get; set; }

    public string? DocumentSha256 { get; set; }

    public DateOnly? AgreedStartDate { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public long RowVersion { get; set; } = 1L;
}
