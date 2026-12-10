using BuildZync.Application.TestSupport;

namespace BuildZync.Application.Tests;

public class SyntheticActorContextFactoryTests
{
    [Fact]
    public async Task Factory_Owner_Can_Read_Via_Fake_Client()
    {
        var factory = new SyntheticActorContextFactory();
        Assert.True(factory.TryCreate(SyntheticFixtureIds.OwnerUserId, out var actor));
        Assert.NotNull(actor);

        var snapshot = await new FakeActiveProjectReadClient()
            .GetSnapshotAsync(SyntheticFixtureIds.ProjectId, actor!);

        Assert.NotNull(snapshot);
        Assert.Equal(SyntheticFixtureIds.ProjectId, snapshot!.ProjectId);
    }
}
