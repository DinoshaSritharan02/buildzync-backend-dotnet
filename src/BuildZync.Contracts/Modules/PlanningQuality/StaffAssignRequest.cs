namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>PM grants SiteSupervisor access to a project.</summary>
public sealed record StaffAssignRequest(
    Guid UserId,
    string AssignedRole = "SiteSupervisor");
