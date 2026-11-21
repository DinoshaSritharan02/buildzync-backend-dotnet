namespace BuildZync.Domain.Modules.AdminGovernance;

/// <summary>
/// Platform user account status (ADM-FR-USER / M7-03).
/// Separate from company verification state machines.
/// </summary>
public enum PlatformAccountStatus
{
    Pending = 0,
    Active = 1,
    Suspended = 2,
    Deactivated = 3
}
