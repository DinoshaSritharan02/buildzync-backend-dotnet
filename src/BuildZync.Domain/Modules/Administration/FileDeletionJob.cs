namespace BuildZync.Domain.Modules.Administration;

public class FileDeletionJob
{
    public required string Id { get; set; }

    public required string FileAssetId { get; set; }

    public required string Reason { get; set; }

    public required string Status { get; set; }

    public int AttemptCount { get; set; } = 0;

    public string? LastErrorCode { get; set; }

    public DateTimeOffset QueuedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }
}
