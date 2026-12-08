namespace BuildZync.Domain.Modules.Procurement;

public class MaterialRequest
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public required string TaskId { get; set; }

    public required string RequestedByUserId { get; set; }

    public required string MaterialName { get; set; }

    public required string Specification { get; set; }

    public required string Unit { get; set; }

    public decimal RequestedQty { get; set; }

    public DateOnly NeedByDate { get; set; }

    public required string Status { get; set; }

    public bool RequiresOwnerSelection { get; set; } = false;

    public string? SelectionCategory { get; set; }

    public string? LinkedDecisionId { get; set; }

    public string SelectionStatus { get; set; } = "NotRequired";

    public string? SelectedOptionName { get; set; }

    public string? PmDecisionNotes { get; set; }

    public string? LinkedClaimId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string? ReviewedByPmUserId { get; set; }
}
