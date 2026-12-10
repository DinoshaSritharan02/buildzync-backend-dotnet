using BuildZync.Application.Identity;
using BuildZync.Domain.Modules.AdminGovernance;
using DomainActorContext = BuildZync.Domain.Common.ActorContext;
using DomainActorRole = BuildZync.Domain.Common.ActorRole;

namespace BuildZync.Application.Features.AdminGovernance;

/// <summary>
/// M1-08 reusable governance authorization decisions.
/// Consumes Domain actor context plus Dev1 session evaluation rules
/// (<see cref="SessionRules"/>). Does not issue tokens or invent MFA proof.
/// </summary>
public static class GovernanceAuthorizationEvaluator
{
    public const string HiddenResourceReason = "Governance resource is not available.";

    public static GovernanceAuthDecision EvaluateMetadataRead(GovernancePrincipal principal)
    {
        var gate = EvaluatePrivilegedGate(principal);
        if (!gate.Allowed)
            return gate;

        return GovernanceAuthDecision.Allow("Privileged Admin may read governance metadata.");
    }

    public static GovernanceAuthDecision EvaluateGovernanceWrite(GovernancePrincipal principal)
    {
        var gate = EvaluatePrivilegedGate(principal);
        if (!gate.Allowed)
            return gate;

        return GovernanceAuthDecision.Allow("Privileged Admin may perform governance metadata writes.");
    }

    /// <summary>
    /// Admin cannot impersonate Owner / Contractor PM / Supervisor business actions.
    /// </summary>
    public static GovernanceAuthDecision EvaluateBusinessImpersonation(
        GovernancePrincipal principal,
        DomainActorRole attemptedBusinessRole)
    {
        if (attemptedBusinessRole is not (
            DomainActorRole.ProjectOwner or DomainActorRole.ContractorPm or DomainActorRole.SiteSupervisor))
        {
            return GovernanceAuthDecision.Deny(
                GovernanceAuthFailure.BusinessActionDenied,
                "Only Owner, Contractor PM, or Supervisor business actions are evaluated here.");
        }

        if (principal.Actor?.Role == DomainActorRole.PlatformAdmin)
        {
            return GovernanceAuthDecision.Deny(
                GovernanceAuthFailure.BusinessActionDenied,
                "Platform Admin cannot impersonate Owner, Contractor PM, or Supervisor business actions.");
        }

        return GovernanceAuthDecision.Deny(
            GovernanceAuthFailure.BusinessActionDenied,
            "Business action is outside Admin governance authority.");
    }

    /// <summary>
    /// Client-supplied org/project claims never expand Admin authority; mismatched
    /// tenant hints are denied. Unauthorized resource probes return a uniform hidden reason.
    /// </summary>
    public static GovernanceAuthDecision EvaluateTenantOrResourceAccess(
        GovernancePrincipal principal,
        Guid? clientSuppliedOrganisationId,
        Guid? clientSuppliedProjectId,
        Guid? restrictedObjectId = null)
    {
        var gate = EvaluatePrivilegedGate(principal);
        if (!gate.Allowed)
        {
            if (restrictedObjectId is not null)
            {
                return GovernanceAuthDecision.Deny(
                    GovernanceAuthFailure.ResourceHidden,
                    HiddenResourceReason);
            }

            return gate;
        }

        if (clientSuppliedOrganisationId is not null
            && principal.Actor!.OrganisationId is Guid actorOrg
            && clientSuppliedOrganisationId != actorOrg)
        {
            return GovernanceAuthDecision.Deny(
                GovernanceAuthFailure.TenantScopeDenied,
                "Client-supplied organisation scope does not expand Admin authority.");
        }

        if (clientSuppliedProjectId is not null
            && principal.Actor!.AssignedProjectIds.Count > 0
            && !principal.Actor.IsAssignedTo(clientSuppliedProjectId.Value))
        {
            return GovernanceAuthDecision.Deny(
                GovernanceAuthFailure.TenantScopeDenied,
                "Client-supplied project scope does not expand Admin authority.");
        }

        // Privileged Admins are platform-scoped; client IDs are ignored as authority.
        return GovernanceAuthDecision.Allow("Trusted Admin scope evaluated; client IDs are non-authoritative.");
    }

    public static GovernanceAuthDecision EvaluatePrivilegedGate(GovernancePrincipal principal)
    {
        if (!principal.IsAuthenticated || principal.Actor is null)
        {
            return GovernanceAuthDecision.Deny(
                GovernanceAuthFailure.Unauthenticated,
                "Authentication is required for governance operations.");
        }

        var session = SessionRules.Evaluate(
            principal.PresentedTokenVersion,
            principal.CurrentTokenVersion,
            principal.SessionExpired,
            principal.SessionRevoked);

        if (!session.Active)
        {
            return GovernanceAuthDecision.Deny(
                GovernanceAuthFailure.SessionInactive,
                $"Admin session is not active ({session.Failure}).");
        }

        var scope = PlatformRoleScopePolicy.EnsureCanGovernAccounts(
            principal.Actor,
            principal.AccountStatus);

        if (!scope.IsSuccess)
        {
            var code = scope.Error!.Code;
            if (code == AdminGovernanceErrorCode.ActorSuspended)
            {
                return GovernanceAuthDecision.Deny(
                    GovernanceAuthFailure.ActorSuspended,
                    scope.Error.Message);
            }

            if (code == AdminGovernanceErrorCode.MfaRequired)
            {
                return GovernanceAuthDecision.Deny(
                    GovernanceAuthFailure.MfaRequired,
                    scope.Error.Message);
            }

            return GovernanceAuthDecision.Deny(
                GovernanceAuthFailure.RoleDenied,
                scope.Error.Message);
        }

        return GovernanceAuthDecision.Allow("Platform Admin with verified MFA and active session.");
    }
}

public enum GovernanceAuthFailure
{
    None = 0,
    Unauthenticated = 1,
    RoleDenied = 2,
    MfaRequired = 3,
    SessionInactive = 4,
    ActorSuspended = 5,
    TenantScopeDenied = 6,
    BusinessActionDenied = 7,
    ResourceHidden = 8
}

public sealed record GovernanceAuthDecision(bool Allowed, GovernanceAuthFailure Failure, string Reason)
{
    public static GovernanceAuthDecision Allow(string reason) =>
        new(true, GovernanceAuthFailure.None, reason);

    public static GovernanceAuthDecision Deny(GovernanceAuthFailure failure, string reason) =>
        new(false, failure, reason);
}

/// <summary>
/// Test/integration principal carrying Domain actor plus Dev1 session/account signals.
/// Production hosts must populate from server-resolved session state, never client MFA flags.
/// </summary>
public sealed record GovernancePrincipal(
    DomainActorContext? Actor,
    bool IsAuthenticated = true,
    PlatformAccountStatus AccountStatus = PlatformAccountStatus.Active,
    long PresentedTokenVersion = 1,
    long CurrentTokenVersion = 1,
    bool SessionExpired = false,
    bool SessionRevoked = false)
{
    public static GovernancePrincipal Unauthenticated() =>
        new(Actor: null, IsAuthenticated: false);

    public static GovernancePrincipal FromActor(
        DomainActorContext actor,
        PlatformAccountStatus accountStatus = PlatformAccountStatus.Active) =>
        new(actor, IsAuthenticated: true, AccountStatus: accountStatus);
}
