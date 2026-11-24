using BuildZync.Domain.Common;

namespace BuildZync.Application.TestSupport;

/// <summary>
/// Trusted, current access facts for the in-memory fixture only. This is not an
/// authentication principal, a session, or a replacement for either ActorContext.
/// The fake reads these facts independently of the caller's assignment claims.
/// </summary>
public sealed record SyntheticActorAccess(
    ActorRole Role,
    bool IsActive,
    IReadOnlyList<Guid> OrganisationMemberships,
    IReadOnlyList<Guid> ProjectGrants);
