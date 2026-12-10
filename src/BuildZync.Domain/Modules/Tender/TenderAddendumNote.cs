namespace BuildZync.Domain.Modules.Tender;

public class TenderAddendumNote
{
    public required string Id { get; set; }

    public string? TenderInvitationId { get; set; }

    public required string ProjectId { get; set; }

    public required string AuthorUserId { get; set; }

    public required string NoteText { get; set; }

    public string? AttachmentUrl { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public required string TenderRoundId { get; set; }

    public int VersionNo { get; set; } = 1;
}
