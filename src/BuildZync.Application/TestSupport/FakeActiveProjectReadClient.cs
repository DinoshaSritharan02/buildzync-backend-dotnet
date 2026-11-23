using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.ActiveProject;
using BuildZync.Domain.Common;

namespace BuildZync.Application.TestSupport;

/// <summary>
/// In-memory Active Project read client for auth-independent unit tests.
/// Enforces assignment/ownership gates without a real authentication provider.
/// </summary>
public sealed class FakeActiveProjectReadClient : IActiveProjectReadClient
{
    private readonly Dictionary<Guid, ActiveProjectSnapshotDto> _projects;

    public FakeActiveProjectReadClient()
        : this([ActiveProjectSyntheticFixture.ColomboVilla])
    {
    }

    public FakeActiveProjectReadClient(IEnumerable<ActiveProjectSnapshotDto> projects)
    {
        _projects = projects.ToDictionary(p => p.ProjectId);
    }

    public Task<ActiveProjectSnapshotDto?> GetSnapshotAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!_projects.TryGetValue(projectId, out var snapshot))
        {
            return Task.FromResult<ActiveProjectSnapshotDto?>(null);
        }

        if (!CanRead(actor, snapshot))
        {
            return Task.FromResult<ActiveProjectSnapshotDto?>(null);
        }

        return Task.FromResult<ActiveProjectSnapshotDto?>(snapshot);
    }

    private static bool CanRead(ActorContext actor, ActiveProjectSnapshotDto snapshot) =>
        actor.Role switch
        {
            ActorRole.ProjectOwner => actor.UserId == snapshot.OwnerUserId,
            ActorRole.ContractorPm => actor.UserId == snapshot.ContractorPmUserId
                && actor.OrganisationId == snapshot.OrganisationId,
            ActorRole.SiteSupervisor => actor.IsAssignedTo(snapshot.ProjectId),
            ActorRole.PlatformAdmin => false, // commercial Active snapshot is not Admin default scope
            _ => false
        };
}
