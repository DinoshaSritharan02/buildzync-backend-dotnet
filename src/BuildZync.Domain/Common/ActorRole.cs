namespace BuildZync.Domain.Common;

/// <summary>
/// Canonical BuildZync actor categories. Backend authorization resolves these
/// from server-side membership, never from client-supplied role strings alone.
/// </summary>
public enum ActorRole
{
    ProjectOwner = 1,
    ContractorPm = 2,
    SiteSupervisor = 3,
    PlatformAdmin = 4
}
