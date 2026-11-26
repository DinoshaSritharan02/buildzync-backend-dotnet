namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>PM creates a SiteSupervisor invitation (token hash opaque; no live Auth).</summary>
public sealed record StaffInviteCreateRequest(
    string Email,
    string Phone,
    string FullName,
    string InviteTokenHash,
    string AssignedRole = "SiteSupervisor");
