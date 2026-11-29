using BuildZync.Domain.Modules.ActiveProject;
using BuildZync.Domain.Modules.AdminGovernance;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Lightweight compile/composition smoke for Dev2 M0 skeletons.
/// Full WebApplicationFactory host tests remain NOT_RUN until Dev1 auth DI lands.
/// </summary>
[Trait("Stakeholder", "Admin")]
public class ActiveAdminSkeletonSmokeTests
{
    [Fact]
    public void Active_And_Admin_Module_Markers_Are_Discoverable()
    {
        Assert.Contains("PlanningQuality", ActiveProjectModuleCatalog.ModuleNames);
        Assert.Equal("Dev2", ActiveProjectModuleCatalog.OwnerDeveloper);
        Assert.Equal("Dev2", AdminGovernanceModule.OwnerDeveloper);
    }
}
