namespace BuildZync.Domain.Modules.Administration;

public class AiFeedbackRecord
{
    public required string Id { get; set; }

    public required string OutputId { get; set; }

    public string? OrgId { get; set; }

    public string? ProjectId { get; set; }

    public required string ReviewerUserId { get; set; }

    public required string Decision { get; set; }

    public string? FeedbackCategory { get; set; }

    public string? FeedbackText { get; set; }

    public string? RevisedPayloadJson { get; set; }

    public string? AdoptedDomainType { get; set; }

    public string? AdoptedDomainId { get; set; }

    public DateTimeOffset ReviewedAt { get; set; }
}
