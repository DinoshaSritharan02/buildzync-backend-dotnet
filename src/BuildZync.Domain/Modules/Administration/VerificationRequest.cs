namespace BuildZync.Domain.Modules.Administration;

public class VerificationRequest
{
    public required string Id { get; set; }

    public required string OrgId { get; set; }

    public required string SubmittedByUserId { get; set; }

    public required string CidaCertificateFileUrl { get; set; }

    public required string BrnDocumentUrl { get; set; }

    public string? TaxClearanceUrl { get; set; }

    public required string Status { get; set; }

    public string? AssignedAdminUserId { get; set; }

    public required string ChecklistState { get; set; }

    public string? RejectionRationale { get; set; }

    public DateTimeOffset? ReviewedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
