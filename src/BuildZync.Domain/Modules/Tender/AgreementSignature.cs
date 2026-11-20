namespace BuildZync.Domain.Modules.Tender;

public class AgreementSignature
{
    public required string Id { get; set; }

    public required string AgreementId { get; set; }

    public required string SignerUserId { get; set; }

    public required string SignerRole { get; set; }

    public required string Action { get; set; }

    public int AgreementVersion { get; set; }

    public required string DocumentSha256 { get; set; }

    public DateTimeOffset SignedAt { get; set; }

    public string? IpHash { get; set; }
}
