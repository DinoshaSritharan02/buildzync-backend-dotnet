using BuildZync.Domain.Modules.Identity;

namespace BuildZync.Domain.Tests;

public class GoogleAuthenticationRulesTests
{
    [Fact]
    public void Google_self_service_allows_only_owner_and_contractor_pm()
    {
        Assert.True(GoogleAuthenticationRules.IsApprovedSelfServiceCategory(GoogleWireCategories.Owner));
        Assert.True(GoogleAuthenticationRules.IsApprovedSelfServiceCategory(GoogleWireCategories.ContractorPm));
        Assert.False(GoogleAuthenticationRules.IsApprovedSelfServiceCategory(AccountCategories.SiteSupervisor));
        Assert.False(GoogleAuthenticationRules.IsApprovedSelfServiceCategory(AccountCategories.PlatformAdmin));
        Assert.True(GoogleAuthenticationRules.IsSupervisorSelfRegistration(AccountCategories.SiteSupervisor));
        Assert.True(GoogleAuthenticationRules.IsAdminCategory(AccountCategories.PlatformAdmin));
        Assert.False(GoogleAuthenticationRules.GoogleLoginChangesOrganisationVerification);
        Assert.False(GoogleAuthenticationRules.GoogleLoginGrantsProjectAccess);
        Assert.False(GoogleAuthenticationRules.GoogleLoginIssuesSession);
        Assert.True(GoogleAuthenticationRules.IsBlockedAccountState(AccountStates.Suspended));
        Assert.True(GoogleAuthenticationRules.IsBlockedAccountState(AccountStates.Deactivated));
        Assert.False(GoogleAuthenticationRules.IsBlockedAccountState(AccountStates.Active));
    }
}
