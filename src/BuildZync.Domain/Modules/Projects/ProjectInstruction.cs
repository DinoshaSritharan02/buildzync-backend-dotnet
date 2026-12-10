namespace BuildZync.Domain.Modules.Projects;

public class ProjectInstruction
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public string? TaskId { get; set; }

    public required string IssuedByPmUserId { get; set; }

    public required string AssignedToUserId { get; set; }

    public required string InstructionText { get; set; }

    public int VersionNo { get; set; } = 1;

    public required string Status { get; set; }

    public DateTimeOffset? AcknowledgedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
