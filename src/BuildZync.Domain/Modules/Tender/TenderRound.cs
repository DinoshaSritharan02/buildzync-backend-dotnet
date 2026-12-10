namespace BuildZync.Domain.Modules.Tender;

public class TenderRound
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public required string OwnerUserId { get; set; }

    public required string Kind { get; set; }

    public required string Status { get; set; }

    public DateTimeOffset? SubmissionDeadlineAt { get; set; }

    public bool TargetBudgetDisclosed { get; set; } = false;

    public int ScopeVersion { get; set; } = 1;

    public DateTimeOffset CreatedAt { get; set; }
}
