namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>Task lifecycle / evidence submit receipt.</summary>
public sealed record TaskExecutionReceiptDto(
    Guid TaskId,
    Guid ProjectId,
    Guid MilestoneId,
    string Status,
    int CompletionPct,
    long RowVersion,
    Guid? EvidenceId,
    string? EvidenceReviewState);
