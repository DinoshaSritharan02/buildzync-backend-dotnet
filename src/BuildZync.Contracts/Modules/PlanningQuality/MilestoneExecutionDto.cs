namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>Milestone lifecycle snapshot for Active Project HTTP.</summary>
public sealed record MilestoneExecutionDto(
    Guid MilestoneId,
    Guid ProjectId,
    string Status,
    bool IsLocked,
    long RowVersion);
