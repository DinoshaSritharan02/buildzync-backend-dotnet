using BuildZync.Application.Identity;

namespace BuildZync.Application.Identity.Integration;

public static class ProtectedOperationBoundary
{
    public static int HttpStatus(bool hasAuthenticatedSession, PermissionDecision permission) =>
        !hasAuthenticatedSession ? 401 : permission.Allowed ? 200 : 403;

    public static PermissionDecision AdminGovernanceEntry(ActorContext actor)
    {
        if (actor.Role != ActorRole.PlatformAdmin)
        {
            return new PermissionDecision(false, "Owner and Contractor authority is not an Admin governance session.");
        }

        if (!actor.MfaVerified)
        {
            return new PermissionDecision(false, "Admin governance requires completed server-side MFA.");
        }

        return new PermissionDecision(false, "Dev2 owns Admin governance business APIs. This identity boundary does not grant them.");
    }

    public static PermissionDecision PrivateContractorResource(ActorContext actor) =>
        new(false, "An authentication session does not grant private contractor or project resources.");
}
