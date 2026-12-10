namespace BuildZync.Domain.Modules.Execution;

public class TaskChatMessage
{
    public required string Id { get; set; }

    public required string TaskId { get; set; }

    public required string SenderUserId { get; set; }

    public required string SenderRole { get; set; }

    public required string MessageText { get; set; }

    public string? PhotoUrl { get; set; }

    public bool IsDefectClarification { get; set; } = false;

    public DateTimeOffset SentAt { get; set; }
}
