using BuildZync.Application.TestSupport;
using BuildZync.Domain.Common;

namespace BuildZync.Application.Tests;

public class FakeActiveProjectReadClientTests
{
    private readonly FakeActiveProjectReadClient _client = new();

    [Fact]
    public async Task Assigned_Supervisor_Can_Read_Synthetic_Active_Project()
    {
        var snapshot = await _client.GetSnapshotAsync(
            SyntheticFixtureIds.ProjectId,
            ActiveProjectSyntheticFixture.AssignedSupervisor());

        Assert.NotNull(snapshot);
        Assert.Equal(nameof(ProjectLifecycleStatus.Active), snapshot!.LifecycleStatus);
        Assert.Equal(2, snapshot.Milestones.Count);
        Assert.Null(snapshot.ContractValue); // Supervisor projection excludes commercial amounts.
    }

    [Fact]
    public async Task Unassigned_Supervisor_Cannot_Read_Project()
    {
        var snapshot = await _client.GetSnapshotAsync(
            SyntheticFixtureIds.ProjectId,
            ActiveProjectSyntheticFixture.UnassignedSupervisor());

        Assert.Null(snapshot);
    }

    [Fact]
    public async Task Owner_And_Pm_Can_Read_Own_Project()
    {
        var ownerView = await _client.GetSnapshotAsync(
            SyntheticFixtureIds.ProjectId,
            ActiveProjectSyntheticFixture.Owner());
        var pmView = await _client.GetSnapshotAsync(
            SyntheticFixtureIds.ProjectId,
            ActiveProjectSyntheticFixture.ContractorPm());

        Assert.NotNull(ownerView);
        Assert.NotNull(pmView);
    }

    [Fact]
    public async Task PlatformAdmin_Does_Not_Receive_Commercial_Active_Snapshot_By_Default()
    {
        var snapshot = await _client.GetSnapshotAsync(
            SyntheticFixtureIds.ProjectId,
            ActiveProjectSyntheticFixture.PlatformAdminWithMfa());

        Assert.Null(snapshot);
    }
}
