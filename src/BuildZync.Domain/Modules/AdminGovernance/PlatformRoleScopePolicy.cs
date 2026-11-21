using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.AdminGovernance;

/// <summary>
/// M7-03 scoped platform role policies for Admin governance writes.
/// Suspended actors are denied; non-Admin roles cannot govern accounts.
/// </summary>
public static class PlatformRoleScopePolicy
{
    public static AdminGovernanceResult<object> EnsureCanGovernAccounts(
        ActorContext actor,
        PlatformAccountStatus? actorAccountStatus = null)
    {
        if (actorAccountStatus == PlatformAccountStatus.Suspended)
        {
            return AdminGovernanceResult<object>.Fail(
                AdminGovernanceErrorCode.ActorSuspended,
                $"Suspended actor '{actor.UserId}' cannot perform governance actions.");
        }

        if (actor.Role != ActorRole.PlatformAdmin)
        {
            return AdminGovernanceResult<object>.Fail(
                AdminGovernanceErrorCode.UnauthorizedWrite,
                $"Role {actor.Role} is not authorised for user/org governance.");
        }

        if (!actor.MfaVerified)
        {
            return AdminGovernanceResult<object>.Fail(
                AdminGovernanceErrorCode.MfaRequired,
                "Platform Admin MFA is required for user/org governance.");
        }

        return AdminGovernanceResult<object>.Ok(new object());
    }

    /// <summary>
    /// Operational staff with Suspended account status cannot exercise project authority.
    /// </summary>
    public static AdminGovernanceResult<object> EnsureNotSuspendedForOperations(
        ActorContext actor,
        PlatformAccountStatus accountStatus)
    {
        if (accountStatus == PlatformAccountStatus.Suspended)
        {
            return AdminGovernanceResult<object>.Fail(
                AdminGovernanceErrorCode.ActorSuspended,
                $"Suspended {actor.Role} '{actor.UserId}' is denied operational access.");
        }

        if (accountStatus == PlatformAccountStatus.Deactivated)
        {
            return AdminGovernanceResult<object>.Fail(
                AdminGovernanceErrorCode.ActorSuspended,
                $"Deactivated {actor.Role} '{actor.UserId}' is denied operational access.");
        }

        return AdminGovernanceResult<object>.Ok(new object());
    }

    public static bool CanReadGovernanceDirectory(ActorContext actor) =>
        actor.IsPlatformAdminWithMfa;
}
