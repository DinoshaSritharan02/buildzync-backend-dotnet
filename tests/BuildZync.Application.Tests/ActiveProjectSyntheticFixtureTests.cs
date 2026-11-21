using BuildZync.Application.TestSupport;

namespace BuildZync.Application.Tests;

public class ActiveProjectSyntheticFixtureTests
{
    [Fact]
    public void ColomboVilla_Has_Consistent_Identity_Graph()
    {
        var project = ActiveProjectSyntheticFixture.ColomboVilla;

        Assert.Equal(SyntheticFixtureIds.ProjectId, project.ProjectId);
        Assert.Equal(SyntheticFixtureIds.OwnerUserId, project.OwnerUserId);
        Assert.Equal(SyntheticFixtureIds.ContractorPmUserId, project.ContractorPmUserId);
        Assert.Equal(SyntheticFixtureIds.SupervisorUserId, project.AssignedSupervisorUserId);
        Assert.Equal(ActiveProjectSyntheticFixture.FixtureName, "colombo-villa-active-v1");
        Assert.True(project.ReportedProgressPercent >= project.PublishedProgressPercent);
        Assert.True(project.PublishedProgressPercent >= project.OwnerAcceptedProgressPercent);
    }
}
