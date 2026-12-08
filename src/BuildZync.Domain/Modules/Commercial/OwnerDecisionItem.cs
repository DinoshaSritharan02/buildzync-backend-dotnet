namespace BuildZync.Domain.Modules.Commercial;

public class OwnerDecisionItem
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public string? MilestoneId { get; set; }

    public required string DecisionCode { get; set; }

    public required string Title { get; set; }

    public required string Description { get; set; }

    public required string Category { get; set; }

    public DateOnly DueDate { get; set; }

    public string Status { get; set; } = "Pending";

    public string? SelectedOptionId { get; set; }

    public string? OwnerChoiceNote { get; set; }

    public DateTimeOffset? DecisionMadeAt { get; set; }

    public long CostImpactMinorUnits { get; set; } = 0L;

    public int TimeImpactDays { get; set; } = 0;

    public DateTimeOffset CreatedAt { get; set; }

    public long RowVersion { get; set; } = 1L;
}
