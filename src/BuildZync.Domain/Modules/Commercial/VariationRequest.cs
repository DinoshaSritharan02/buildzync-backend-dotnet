namespace BuildZync.Domain.Modules.Commercial;

public class VariationRequest
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public string? RelatedMilestoneId { get; set; }

    public required string RequestCode { get; set; }

    public required string Title { get; set; }

    public required string Description { get; set; }

    public long CostImpactMinorUnits { get; set; }

    public int TimeImpactDays { get; set; }

    public required string InitiatorRole { get; set; }

    public required string InitiatorUserId { get; set; }

    public required string Status { get; set; }

    public string OwnerApprovalStatus { get; set; } = "Pending";

    public string ContractorApprovalStatus { get; set; } = "Pending";

    public bool AppliedToContract { get; set; } = false;

    public DateTimeOffset? ApprovedAt { get; set; }

    public string? DecidedByOwnerUserId { get; set; }

    public string? RejectionReason { get; set; }

    public int ProposalVersion { get; set; } = 1;

    public DateTimeOffset CreatedAt { get; set; }

    public long RowVersion { get; set; } = 1L;
}
