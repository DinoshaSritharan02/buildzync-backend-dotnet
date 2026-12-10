namespace BuildZync.Domain.Modules.PlanningQuality.Execution;

/// <summary>Single-task contribution toward milestone progress aggregation.</summary>
public sealed record TaskProgressInput(Guid TaskId, int CompletionPct);
