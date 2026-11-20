namespace BuildZync.Domain.Modules.Workforce;

public class SafetyIncident
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public required string ReportedBySupervisorUserId { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    public required string Severity { get; set; }

    public required string Summary { get; set; }

    public required string Status { get; set; }

    public string? ReviewedByPmUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
