namespace BuildZync.Domain.Modules.Execution;

public class TechnicalRfi
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public string? TaskId { get; set; }

    public required string RaisedByUserId { get; set; }

    public string? AssignedToUserId { get; set; }

    public required string RfiNumber { get; set; }

    public required string Subject { get; set; }

    public required string QuestionText { get; set; }

    public required string Status { get; set; }

    public string Urgency { get; set; } = "Medium";

    public string? ResponseText { get; set; }

    public string? RespondedByUserId { get; set; }

    public DateTimeOffset? RespondedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
