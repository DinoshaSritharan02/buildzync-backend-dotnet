namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>Start a NotStarted task → InProgress (assignment required).</summary>
public sealed record TaskStartRequest(long ExpectedRowVersion);
