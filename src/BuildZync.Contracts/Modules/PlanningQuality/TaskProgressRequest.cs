namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>Supervisor/PM updates task completion_pct (exact row version; no double-count).</summary>
public sealed record TaskProgressRequest(
    int CompletionPct,
    long ExpectedRowVersion);
