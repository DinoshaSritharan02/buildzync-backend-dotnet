namespace BuildZync.Domain.Modules.AdminGovernance;

/// <summary>Authorised announcement audience scopes (platform notices only).</summary>
public enum AnnouncementAudienceScope
{
    AllEligibleUsers = 0,
    ContractorsOnly = 1,
    OwnersOnly = 2,
    PlatformStaff = 3
}
