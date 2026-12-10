using BuildZync.Application.TestSupport;
using BuildZync.Domain.Common;

namespace BuildZync.Application.Tests;

/// <summary>Application-policy checks against synthetic trusted state; no HTTP/session/DB claims.</summary>
public class M0ContractTenantIsolationTests
{
    private static readonly Guid OtherId = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");

    public static TheoryData<string> DenialCases => new()
    {
        "anonymous", "unknown-user", "empty-user", "wrong-project", "owner-other-project",
        "pm-other-organisation", "pm-no-organisation", "pm-invalid-membership", "pm-foreign-invitation",
        "supervisor-other-organisation", "supervisor-wrong-identity", "supervisor-unassigned",
        "supervisor-revoked-grant", "supervisor-revoked-membership", "supervisor-stale-claim",
        "supervisor-null-assignments", "suspended-owner", "suspended-pm", "suspended-supervisor",
        "owner-revoked-grant", "owner-role-escalation", "unknown-role", "admin-mfa", "admin-no-mfa",
        "missing-access-record", "missing-current-grants", "missing-current-memberships"
    };

    [Theory]
    [MemberData(nameof(DenialCases))]
    public async Task Protected_projection_is_denied_without_current_participant_authority(string scenario)
    {
        var snapshot = ActiveProjectSyntheticFixture.ColomboVilla;
        var access = ActiveProjectSyntheticFixture.CreateAccessDirectory();
        ActorContext actor = ActiveProjectSyntheticFixture.AssignedSupervisor();
        var projectId = snapshot.ProjectId;

        switch (scenario)
        {
            case "anonymous": actor = null!; break;
            case "unknown-user": actor = actor with { UserId = OtherId }; break;
            case "empty-user": actor = actor with { UserId = Guid.Empty }; break;
            case "wrong-project": projectId = OtherId; break;
            case "owner-other-project":
                actor = ActiveProjectSyntheticFixture.Owner();
                snapshot = snapshot with { OwnerUserId = OtherId };
                break;
            case "pm-other-organisation":
                actor = ActiveProjectSyntheticFixture.ContractorPm() with { OrganisationId = OtherId }; break;
            case "pm-no-organisation":
                actor = ActiveProjectSyntheticFixture.ContractorPm() with { OrganisationId = null }; break;
            case "pm-invalid-membership":
                actor = ActiveProjectSyntheticFixture.ContractorPm();
                access[actor.UserId] = access[actor.UserId] with { OrganisationMemberships = [OtherId] }; break;
            case "pm-foreign-invitation":
                actor = ActiveProjectSyntheticFixture.ContractorPm();
                snapshot = snapshot with { ContractorPmUserId = OtherId, OrganisationId = OtherId }; break;
            case "supervisor-other-organisation": actor = actor with { OrganisationId = OtherId }; break;
            case "supervisor-wrong-identity":
                // Even a current same-org grant cannot impersonate this project's assigned supervisor.
                actor = ActiveProjectSyntheticFixture.UnassignedSupervisor() with { AssignedProjectIds = [projectId] };
                access[actor.UserId] = access[actor.UserId] with { ProjectGrants = [projectId] }; break;
            case "supervisor-unassigned": actor = ActiveProjectSyntheticFixture.UnassignedSupervisor(); break;
            case "supervisor-revoked-grant":
                access[actor.UserId] = access[actor.UserId] with { ProjectGrants = [] }; break;
            case "supervisor-revoked-membership":
                access[actor.UserId] = access[actor.UserId] with { OrganisationMemberships = [] }; break;
            case "supervisor-stale-claim": actor = actor with { AssignedProjectIds = [] }; break;
            case "supervisor-null-assignments": actor = actor with { AssignedProjectIds = null! }; break;
            case "suspended-owner": actor = ActiveProjectSyntheticFixture.Owner(); goto case "suspended-supervisor";
            case "suspended-pm": actor = ActiveProjectSyntheticFixture.ContractorPm(); goto case "suspended-supervisor";
            case "suspended-supervisor": access[actor.UserId] = access[actor.UserId] with { IsActive = false }; break;
            case "owner-revoked-grant":
                actor = ActiveProjectSyntheticFixture.Owner();
                access[actor.UserId] = access[actor.UserId] with { ProjectGrants = [] }; break;
            case "owner-role-escalation":
                actor = ActiveProjectSyntheticFixture.Owner() with { Role = ActorRole.ContractorPm }; break;
            case "unknown-role": actor = actor with { Role = (ActorRole)999 }; break;
            case "admin-mfa": actor = ActiveProjectSyntheticFixture.PlatformAdminWithMfa(); break;
            case "admin-no-mfa": actor = ActiveProjectSyntheticFixture.PlatformAdminWithoutMfa(); break;
            case "missing-access-record": access.Remove(actor.UserId); break;
            case "missing-current-grants":
                access[actor.UserId] = access[actor.UserId] with { ProjectGrants = null! }; break;
            case "missing-current-memberships":
                access[actor.UserId] = access[actor.UserId] with { OrganisationMemberships = null! }; break;
            default: throw new ArgumentOutOfRangeException(nameof(scenario));
        }

        var client = new FakeActiveProjectReadClient([snapshot], access);
        Assert.Null(await client.GetSnapshotAsync(projectId, actor));
    }

    [Theory]
    [InlineData(ActorRole.ProjectOwner)]
    [InlineData(ActorRole.ContractorPm)]
    [InlineData(ActorRole.SiteSupervisor)]
    public async Task Current_participants_receive_the_same_canonical_project(ActorRole role)
    {
        var actor = role switch
        {
            ActorRole.ProjectOwner => ActiveProjectSyntheticFixture.Owner(),
            ActorRole.ContractorPm => ActiveProjectSyntheticFixture.ContractorPm(),
            _ => ActiveProjectSyntheticFixture.AssignedSupervisor()
        };
        var snapshot = await new FakeActiveProjectReadClient().GetSnapshotAsync(SyntheticFixtureIds.ProjectId, actor);
        Assert.NotNull(snapshot);
        Assert.Equal(SyntheticFixtureIds.ProjectId, snapshot.ProjectId);
        Assert.Equal(SyntheticFixtureIds.OrganisationId, snapshot.OrganisationId);
        Assert.Equal("Active", snapshot.LifecycleStatus);
        if (role == ActorRole.SiteSupervisor) Assert.Null(snapshot.ContractValue);
        else Assert.Same(ActiveProjectSyntheticFixture.ColomboVilla, snapshot);
    }

    [Fact]
    public async Task Revocation_is_rechecked_after_a_successful_read_with_the_same_actor()
    {
        var access = ActiveProjectSyntheticFixture.CreateAccessDirectory();
        var actor = ActiveProjectSyntheticFixture.AssignedSupervisor();
        var client = new FakeActiveProjectReadClient([ActiveProjectSyntheticFixture.ColomboVilla], access);
        Assert.NotNull(await client.GetSnapshotAsync(SyntheticFixtureIds.ProjectId, actor));
        access[actor.UserId] = access[actor.UserId] with { ProjectGrants = [] };
        Assert.Null(await client.GetSnapshotAsync(SyntheticFixtureIds.ProjectId, actor));
    }

    [Fact]
    public async Task Inconsistent_project_identity_cannot_reuse_the_original_grant()
    {
        var snapshot = ActiveProjectSyntheticFixture.ColomboVilla with { ProjectId = OtherId };
        var actor = ActiveProjectSyntheticFixture.Owner() with { AssignedProjectIds = [OtherId] };
        Assert.Null(await new FakeActiveProjectReadClient([snapshot]).GetSnapshotAsync(OtherId, actor));
    }

    [Fact]
    public void Empty_participant_identity_is_rejected_before_any_read()
    {
        var snapshot = ActiveProjectSyntheticFixture.ColomboVilla with { OrganisationId = Guid.Empty };
        Assert.Throws<ArgumentException>(() => new FakeActiveProjectReadClient([snapshot]));
    }

    [Fact]
    public async Task Cancellation_is_observed_without_returning_a_projection()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FakeActiveProjectReadClient()
            .GetSnapshotAsync(SyntheticFixtureIds.ProjectId, ActiveProjectSyntheticFixture.Owner(), cancellation.Token));
    }

    [Fact]
    public void Access_directories_are_isolated_between_tests()
    {
        var first = ActiveProjectSyntheticFixture.CreateAccessDirectory();
        first.Clear();
        Assert.NotEmpty(ActiveProjectSyntheticFixture.CreateAccessDirectory());
    }
}
