using BuildZync.Application.TestSupport;
using BuildZync.Domain.Common;

namespace BuildZync.Application.Tests;

public class M0TwoProjectIsolationTests
{
    private static readonly Guid ProjectB = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
    private static readonly Guid OrgB = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb");
    private static readonly Guid OwnerB = Guid.Parse("cccccccc-cccc-4ccc-8ccc-cccccccccccc");
    private static readonly Guid PmB = Guid.Parse("dddddddd-dddd-4ddd-8ddd-dddddddddddd");
    private static readonly Guid SupervisorB = Guid.Parse("eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee");

    [Fact]
    public async Task Two_existing_projects_allow_only_their_own_currently_granted_owners()
    {
        var a = ActiveProjectSyntheticFixture.ColomboVilla;
        var b = a with { ProjectId = ProjectB, OrganisationId = OrgB, OwnerUserId = OwnerB,
            ContractorPmUserId = PmB, AssignedSupervisorUserId = SupervisorB };
        var access = ActiveProjectSyntheticFixture.CreateAccessDirectory();
        access[OwnerB] = new(ActorRole.ProjectOwner, true, [], [ProjectB]);
        access[PmB] = new(ActorRole.ContractorPm, true, [OrgB], [ProjectB]);
        access[SupervisorB] = new(ActorRole.SiteSupervisor, true, [OrgB], [ProjectB]);
        var client = new FakeActiveProjectReadClient([a, b], access);
        var ownerA = ActiveProjectSyntheticFixture.Owner();
        var ownerB = new ActorContext(OwnerB, ActorRole.ProjectOwner, null, [ProjectB], false);
        var pmB = new ActorContext(PmB, ActorRole.ContractorPm, OrgB, [ProjectB], false);

        Assert.NotNull(await client.GetSnapshotAsync(a.ProjectId, ownerA));
        Assert.NotNull(await client.GetSnapshotAsync(ProjectB, ownerB));
        Assert.NotNull(await client.GetSnapshotAsync(ProjectB, pmB));
        Assert.Null(await client.GetSnapshotAsync(ProjectB, ownerA));
        Assert.Null(await client.GetSnapshotAsync(a.ProjectId, ownerB));
        Assert.Null(await client.GetSnapshotAsync(ProjectB, ownerA with { AssignedProjectIds = [ProjectB] }));
        Assert.Null(await client.GetSnapshotAsync(a.ProjectId, ownerB with { AssignedProjectIds = [a.ProjectId] }));

        // A current grant alone cannot turn another organisation's PM into B's participant.
        var pmA = ActiveProjectSyntheticFixture.ContractorPm() with { AssignedProjectIds = [ProjectB] };
        access[pmA.UserId] = access[pmA.UserId] with { ProjectGrants = [ProjectB] };
        Assert.Null(await client.GetSnapshotAsync(ProjectB, pmA));
        Assert.Null(await client.GetSnapshotAsync(ProjectB, pmB with { OrganisationId = a.OrganisationId }));
        access[PmB] = access[PmB] with { OrganisationMemberships = [a.OrganisationId] };
        Assert.Null(await client.GetSnapshotAsync(ProjectB, pmB));

        access[OwnerB] = access[OwnerB] with { ProjectGrants = [] };
        Assert.Null(await client.GetSnapshotAsync(ProjectB, ownerB));
        Assert.Null(await client.GetSnapshotAsync(ProjectB, ownerB with { AssignedProjectIds = [ProjectB] }));
    }

    [Fact]
    public async Task Custom_project_requires_its_own_explicit_trusted_directory()
    {
        var a = ActiveProjectSyntheticFixture.ColomboVilla;
        var b = a with { ProjectId = ProjectB, OrganisationId = OrgB, OwnerUserId = OwnerB,
            ContractorPmUserId = PmB, AssignedSupervisorUserId = SupervisorB };
        var ownerB = new ActorContext(OwnerB, ActorRole.ProjectOwner, null, [ProjectB], false);
        var defaultOwner = ActiveProjectSyntheticFixture.Owner();
        var withoutDirectory = new FakeActiveProjectReadClient([a, b]);
        Assert.Null(await withoutDirectory.GetSnapshotAsync(ProjectB, ownerB));
        Assert.Null(await withoutDirectory.GetSnapshotAsync(a.ProjectId, defaultOwner));
        var trusted = new Dictionary<Guid, SyntheticActorAccess>
        { [OwnerB] = new(ActorRole.ProjectOwner, true, [], [ProjectB]) };
        var withDirectory = new FakeActiveProjectReadClient([b], trusted);
        Assert.NotNull(await withDirectory.GetSnapshotAsync(ProjectB, ownerB));
        Assert.Null(await withDirectory.GetSnapshotAsync(a.ProjectId, defaultOwner));
        trusted[OwnerB] = trusted[OwnerB] with { IsActive = false };
        Assert.Null(await withDirectory.GetSnapshotAsync(ProjectB, ownerB));
        Assert.NotNull(await new FakeActiveProjectReadClient().GetSnapshotAsync(a.ProjectId, defaultOwner));
    }
}
