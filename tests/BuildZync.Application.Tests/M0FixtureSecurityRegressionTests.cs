using BuildZync.Application.TestSupport;

namespace BuildZync.Application.Tests;

public class M0FixtureSecurityRegressionTests
{
    [Fact]
    public async Task Assigned_supervisor_from_another_organisation_is_denied()
    {
        var actor = ActiveProjectSyntheticFixture.AssignedSupervisor() with
        { OrganisationId = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa") };
        Assert.Null(await new FakeActiveProjectReadClient().GetSnapshotAsync(SyntheticFixtureIds.ProjectId, actor));
    }

    [Fact]
    public async Task Another_supervisor_cannot_claim_the_assignment()
    {
        var actor = ActiveProjectSyntheticFixture.UnassignedSupervisor() with
        { AssignedProjectIds = [SyntheticFixtureIds.ProjectId] };
        Assert.Null(await new FakeActiveProjectReadClient().GetSnapshotAsync(SyntheticFixtureIds.ProjectId, actor));
    }

    [Fact]
    public async Task Assigned_supervisor_does_not_receive_commercial_amounts()
    {
        var snapshot = await new FakeActiveProjectReadClient().GetSnapshotAsync(
            SyntheticFixtureIds.ProjectId, ActiveProjectSyntheticFixture.AssignedSupervisor());
        Assert.NotNull(snapshot);
        Assert.Null(snapshot.ContractValue);
    }
}
