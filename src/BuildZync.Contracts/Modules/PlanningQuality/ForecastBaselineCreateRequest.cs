namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>Create a locked forecast baseline from current task planning inputs (no AI invoke).</summary>
public sealed record ForecastBaselineCreateRequest(
    string Notes = "baseline");
