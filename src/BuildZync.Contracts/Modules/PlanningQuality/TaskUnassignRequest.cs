namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>PM clears task assignee when not InProgress/ReadyForInspection.</summary>
public sealed record TaskUnassignRequest(long ExpectedRowVersion);
