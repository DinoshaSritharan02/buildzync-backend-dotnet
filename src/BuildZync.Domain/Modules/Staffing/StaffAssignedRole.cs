namespace BuildZync.Domain.Modules.Staffing;

/// <summary>
/// Invitable / assignable staff roles (DB v3.2 T05/T06).
/// SiteEngineer remains feature-gated — M4-03 only activates SiteSupervisor.
/// </summary>
public enum StaffAssignedRole
{
    SiteSupervisor = 0
}
