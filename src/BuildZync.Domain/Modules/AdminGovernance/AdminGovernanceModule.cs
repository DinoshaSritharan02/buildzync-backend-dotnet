namespace BuildZync.Domain.Modules.AdminGovernance;

/// <summary>
/// Dev2-owned Admin governance business module (M0-09 / M7).
/// Consumes Dev1 identity/MFA; never grants commercial project authority.
/// </summary>
public static class AdminGovernanceModule
{
    public const string Name = "AdminGovernance";
    public const string OwnerDeveloper = "Dev2";
    public const string UserOrgSlice = "M7-03";
    public const string RegistrySlice = "M7-04";
    public const string AnnouncementSlice = "M7-05";
    public const string SettingsSlice = "M7-06";
}
