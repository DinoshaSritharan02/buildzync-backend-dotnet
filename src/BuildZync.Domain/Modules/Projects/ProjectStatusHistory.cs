namespace BuildZync.Domain.Modules.Projects;

public class ProjectStatusHistory
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public required string PreviousStatus { get; set; }

    public required string NewStatus { get; set; }

    public required string ChangedByUserId { get; set; }

    public string? ReasonOrNotes { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
