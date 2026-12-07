namespace BuildZync.Domain.Modules.Commercial;

public class DigitalHandover
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public required string Status { get; set; }

    public string? CompletionCertificateUrl { get; set; }

    public DateOnly? KeysHandedOverDate { get; set; }

    public string? WarrantyDocsPackUrl { get; set; }

    public bool FinalPaymentCleared { get; set; } = false;

    public string? ReturnReason { get; set; }

    public required string HandedOverByPmUserId { get; set; }

    public DateTimeOffset? AcceptedByOwnerAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? SubmittedAt { get; set; }

    public string? AcknowledgedByOwnerUserId { get; set; }

    public string? CompletionFileAssetId { get; set; }

    public string? WarrantyFileAssetId { get; set; }

    public int PackageVersion { get; set; } = 1;

    public bool IsFinalLocked { get; set; } = false;

    public long RowVersion { get; set; } = 1L;

    public string ChecklistJson { get; set; } = "[]";

    public string PrivateDocumentsJson { get; set; } = "[]";
}
