namespace BuildZync.Domain.Modules.Execution;

public class QualityInspection
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public string? TaskId { get; set; }

    public required string MilestoneId { get; set; }

    public required string InspectorUserId { get; set; }

    public required string InspectionType { get; set; }

    public DateOnly InspectionDate { get; set; }

    public required string Status { get; set; }

    public required string ChecklistResults { get; set; }

    public string? Remarks { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
