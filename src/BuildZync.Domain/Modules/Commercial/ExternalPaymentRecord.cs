namespace BuildZync.Domain.Modules.Commercial;

public class ExternalPaymentRecord
{
    public required string Id { get; set; }

    public required string ClaimId { get; set; }

    public required string ProjectId { get; set; }

    public required string PaymentRef { get; set; }

    public required string PaymentMethod { get; set; }

    public required string BankName { get; set; }

    public long AmountPaidMinorUnits { get; set; }

    public DateOnly PaymentDate { get; set; }

    public string? SlipImageUrl { get; set; }

    public string PmVerificationStatus { get; set; } = "PendingPM";

    public string? VerifiedByPmUserId { get; set; }

    public DateTimeOffset? VerifiedAt { get; set; }

    public string? Notes { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public long? ReceivedAmountMinorUnits { get; set; }

    public DateTimeOffset? ReconciledAt { get; set; }

    public string? SlipFileAssetId { get; set; }

    public long RowVersion { get; set; } = 1L;
}
