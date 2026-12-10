using BuildZync.Application.Abstractions;
using BuildZync.Domain.Common;

namespace BuildZync.Application.TestSupport;

/// <summary>
/// Maps synthetic fixture user ids to <see cref="ActorContext"/>.
/// Role/org/project grants come from the trusted directory — never from client role strings.
/// </summary>
public sealed class SyntheticActorContextFactory : ISyntheticActorContextFactory
{
    private readonly IReadOnlyDictionary<Guid, SyntheticActorAccess> _access;

    public SyntheticActorContextFactory()
        : this(ActiveProjectSyntheticFixture.CreateAccessDirectory())
    {
    }

    public SyntheticActorContextFactory(IReadOnlyDictionary<Guid, SyntheticActorAccess> access)
    {
        _access = access ?? throw new ArgumentNullException(nameof(access));
    }

    public bool IsEnabled => true;

    public bool TryCreate(Guid userId, out ActorContext? actor)
    {
        actor = null;
        if (userId == Guid.Empty ||
            !_access.TryGetValue(userId, out var current) ||
            current is null ||
            !current.IsActive)
        {
            return false;
        }

        // Reuse canonical fixture actors so HTTP wiring matches unit-tested CanRead gates.
        actor = userId switch
        {
            _ when userId == SyntheticFixtureIds.OwnerUserId => ActiveProjectSyntheticFixture.Owner(),
            _ when userId == SyntheticFixtureIds.ContractorPmUserId => ActiveProjectSyntheticFixture.ContractorPm(),
            _ when userId == SyntheticFixtureIds.SupervisorUserId => ActiveProjectSyntheticFixture.AssignedSupervisor(),
            _ when userId == SyntheticFixtureIds.UnassignedSupervisorUserId => ActiveProjectSyntheticFixture.UnassignedSupervisor(),
            _ when userId == SyntheticFixtureIds.AdminUserId => ActiveProjectSyntheticFixture.PlatformAdminWithMfa(),
            _ => BuildFromAccess(userId, current)
        };
        return actor is not null;
    }

    private static ActorContext BuildFromAccess(Guid userId, SyntheticActorAccess current)
    {
        Guid? organisationId = current.OrganisationMemberships.Count > 0
            ? current.OrganisationMemberships[0]
            : null;

        return new ActorContext(
            userId,
            current.Role,
            organisationId,
            current.ProjectGrants,
            MfaVerified: current.Role == ActorRole.PlatformAdmin);
    }
}

/// <summary>Production / non-fixture hosts — synthetic actor headers must not authorize.</summary>
public sealed class DisabledSyntheticActorContextFactory : ISyntheticActorContextFactory
{
    public bool IsEnabled => false;

    public bool TryCreate(Guid userId, out ActorContext? actor)
    {
        actor = null;
        return false;
    }
}
