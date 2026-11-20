namespace BuildZync.Domain.Modules.Tender;

public class QuotationClarification
{
    public required string Id { get; set; }

    public required string QuotationId { get; set; }

    public required string SenderUserId { get; set; }

    public required string RecipientUserId { get; set; }

    public required string MessageText { get; set; }

    public string? AttachmentUrl { get; set; }

    public DateTimeOffset SentAt { get; set; }
}
