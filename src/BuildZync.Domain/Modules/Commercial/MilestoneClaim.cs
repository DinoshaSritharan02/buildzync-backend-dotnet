namespace BuildZync.Domain.Modules.Commercial;

public class MilestoneClaim
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public string? MilestoneId { get; set; }

    public required string ClaimNumber { get; set; }

    public string ClaimType { get; set; } = "MilestoneProgress";

    public long BaseAmountMinorUnits { get; set; }

    public long VariationAmountMinorUnits { get; set; } = 0L;

    public long UnforeseenAmountMinorUnits { get; set; } = 0L;

    public long TotalClaimedMinorUnits { get; set; }

    public required string Status { get; set; }

    public DateTimeOffset? SubmittedAt { get; set; }

    public DateTimeOffset? ApprovedAt { get; set; }

    public string? RejectionReason { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string? SourceReferenceId { get; set; }

    public string? ApprovedByOwnerUserId { get; set; }

    public long RowVersion { get; set; } = 1L;
}
