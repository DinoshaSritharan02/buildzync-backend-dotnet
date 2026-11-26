namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>PM assigns a task to a supervisor (exact row version).</summary>
public sealed record TaskAssignRequest(
    Guid AssigneeUserId,
    long ExpectedRowVersion);
