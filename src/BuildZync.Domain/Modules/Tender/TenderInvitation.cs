namespace BuildZync.Domain.Modules.Tender;

public class TenderInvitation
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public required string OrgId { get; set; }

    public required string InvitedByUserId { get; set; }

    public required string TenderTitle { get; set; }

    public required string TenderRefNo { get; set; }

    public required string Status { get; set; }

    public DateOnly SubmissionDeadline { get; set; }

    public string? SubmittedQuotationId { get; set; }

    public string? DeclinedReason { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public required string TenderRoundId { get; set; }

    public DateTimeOffset? AcceptedAt { get; set; }

    public DateTimeOffset? ResponseDueAt { get; set; }
}
