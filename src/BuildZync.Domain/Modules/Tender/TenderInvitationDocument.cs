namespace BuildZync.Domain.Modules.Tender;

public class TenderInvitationDocument
{
    public required string Id { get; set; }

    public required string TenderInvitationId { get; set; }

    public required string ProjectAttachmentId { get; set; }

    public DateTimeOffset SharedAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public required string CreatedByUserId { get; set; }
}
