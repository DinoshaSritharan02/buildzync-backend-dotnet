using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.ActiveProject;
using BuildZync.Domain.Common;

namespace BuildZync.Application.TestSupport;

/// <summary>
/// In-memory Active Project read client for auth-independent unit tests.
/// Enforces current synthetic account/membership/grant and participant gates.
/// This is application-policy test evidence, not live HTTP/DB authorization.
/// </summary>
public sealed class FakeActiveProjectReadClient : IActiveProjectReadClient
{
    private readonly Dictionary<Guid, ActiveProjectSnapshotDto> _projects;
    private readonly IReadOnlyDictionary<Guid, SyntheticActorAccess> _access;

    public FakeActiveProjectReadClient()
        : this([ActiveProjectSyntheticFixture.ColomboVilla], ActiveProjectSyntheticFixture.CreateAccessDirectory())
    {
    }

    public FakeActiveProjectReadClient(IEnumerable<ActiveProjectSnapshotDto> projects)
        // Custom graphs have no authority until the caller supplies a trusted directory.
        : this(projects, new Dictionary<Guid, SyntheticActorAccess>())
    {
    }

    public FakeActiveProjectReadClient(
        IEnumerable<ActiveProjectSnapshotDto> projects,
        IReadOnlyDictionary<Guid, SyntheticActorAccess> access)
    {
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentNullException.ThrowIfNull(access);
        _projects = projects.ToDictionary(p => p.ProjectId);
        if (_projects.Values.Any(p => p.ProjectId == Guid.Empty || p.OrganisationId == Guid.Empty
            || p.OwnerUserId == Guid.Empty || p.ContractorPmUserId == Guid.Empty
            || p.AssignedSupervisorUserId == Guid.Empty))
        {
            throw new ArgumentException("Synthetic project participants require nonempty canonical IDs.", nameof(projects));
        }

        _access = access;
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

        // The source permission contract excludes commercial amounts from Supervisor views.
        // This nullable field can be withheld without inventing a production DTO shape.
        var projection = actor.Role == ActorRole.SiteSupervisor
            ? snapshot with { ContractValue = null }
            : snapshot;
        return Task.FromResult<ActiveProjectSnapshotDto?>(projection);
    }

    private bool CanRead(ActorContext actor, ActiveProjectSnapshotDto snapshot)
    {
        if (actor is null || actor.UserId == Guid.Empty
            || !_access.TryGetValue(actor.UserId, out var current) || current is null
            || !current.IsActive || current.Role != actor.Role
            || current.ProjectGrants?.Contains(snapshot.ProjectId) != true
            || actor.AssignedProjectIds?.Contains(snapshot.ProjectId) != true)
        {
            return false;
        }

        var organisationMatches = actor.OrganisationId == snapshot.OrganisationId
            && current.OrganisationMemberships?.Contains(snapshot.OrganisationId) == true;

        return actor.Role switch
        {
            ActorRole.ProjectOwner => actor.UserId == snapshot.OwnerUserId,
            ActorRole.ContractorPm => actor.UserId == snapshot.ContractorPmUserId
                && organisationMatches,
            ActorRole.SiteSupervisor => actor.UserId == snapshot.AssignedSupervisorUserId
                && organisationMatches,
            ActorRole.PlatformAdmin => false, // commercial Active snapshot is not Admin default scope
            _ => false
        };
    }
}
