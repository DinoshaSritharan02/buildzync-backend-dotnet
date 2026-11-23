namespace BuildZync.Domain.Modules.Identity;

public static class AccountStates
{
    public const string Pending = "Pending";

    public const string Active = "Active";

    public const string Suspended = "Suspended";

    public const string Deactivated = "Deactivated";
}

public static class AccountCategories
{
    public const string ProjectOwner = "ProjectOwner";

    public const string ContractorPm = "ContractorPM";

    public const string SiteSupervisor = "SiteSupervisor";

    public const string PlatformAdmin = "PlatformAdmin";
}

public static class GoogleWireCategories
{
    public const string Owner = "OWNER";

    public const string ContractorPm = "CONTRACTOR_PM";
}

public static class GoogleClientPlatforms
{
    public const string FlutterOwner = "FlutterOwner";

    public const string AngularContractor = "AngularContractor";
}

public static class GoogleAuthenticationRules
{
    public static bool IsApprovedSelfServiceCategory(string? requestedCategory) =>
        requestedCategory is GoogleWireCategories.Owner or GoogleWireCategories.ContractorPm;

    public static bool IsApprovedClientPlatform(string? clientPlatform) =>
        clientPlatform is GoogleClientPlatforms.FlutterOwner or GoogleClientPlatforms.AngularContractor;

    public static bool IsSupervisorSelfRegistration(string? requestedCategory) =>
        requestedCategory is AccountCategories.SiteSupervisor or "SITE_SUPERVISOR" or "SiteSupervisor";

    public static bool IsAdminCategory(string? category) =>
        category is AccountCategories.PlatformAdmin or "PLATFORM_ADMIN" or "PlatformAdmin";

    public static bool IsBlockedAccountState(string? accountState) =>
        accountState is AccountStates.Suspended or AccountStates.Deactivated;

    public static bool GoogleLoginChangesOrganisationVerification => false;

    public static bool GoogleLoginGrantsProjectAccess => false;

    public static bool GoogleLoginIssuesSession => false;
}
