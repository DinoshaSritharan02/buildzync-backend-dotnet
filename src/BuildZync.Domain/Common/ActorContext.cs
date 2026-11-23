namespace BuildZync.Domain.Common;

/// <summary>
/// Server-resolved actor context used by Active Project and Admin governance policies.
/// Production code must populate this from authenticated session + membership checks.
/// Test doubles may construct instances for auth-independent unit tests only.
/// </summary>
public sealed record ActorContext(
    Guid UserId,
    ActorRole Role,
    Guid? OrganisationId,
    IReadOnlyList<Guid> AssignedProjectIds,
    bool MfaVerified)
{
    public bool IsAssignedTo(Guid projectId) =>
        AssignedProjectIds.Contains(projectId);

    public bool IsPlatformAdminWithMfa =>
        Role == ActorRole.PlatformAdmin && MfaVerified;
}
