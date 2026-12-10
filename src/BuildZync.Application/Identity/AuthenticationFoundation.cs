namespace BuildZync.Application.Identity;

public enum ActorRole
{
    Owner,
    ContractorPm,
    SiteSupervisor,
    PlatformAdmin
}

public sealed record ActorContext
{
    public required string UserId { get; init; }

    public required ActorRole Role { get; init; }

    public string? OrganisationId { get; init; }

    public bool MfaVerified { get; init; }
}

public sealed record GoogleAttemptResult(bool Started, string? AttemptId, string Reason)
{
    public const string Maturity = "OPEN_POLICY";
}

public interface IGoogleOidcClient
{
    GoogleAttemptResult BeginAttempt();

    OidcCallbackResult CompleteCallback(OidcCallbackInput input);
}

public sealed record OidcCallbackInput(string? ClientState, string? ClientNonce, string? ClientCodeVerifier, string? Issuer, string? Subject);

public enum OidcFailure
{
    None,
    NotConfigured
}

public sealed record OidcCallbackResult(bool Accepted, string? SessionToken, OidcFailure Failure, string Reason);

public enum SessionFailure
{
    None,
    NotConfigured,
    Expired,
    Revoked,
    TokenVersionMismatch
}

public sealed record SessionInspection(bool Active, SessionFailure Failure);

public static class SessionRules
{
    public static SessionInspection Evaluate(long presentedTokenVersion, long currentTokenVersion, bool expired, bool revoked)
    {
        if (presentedTokenVersion != currentTokenVersion)
        {
            return new SessionInspection(false, SessionFailure.TokenVersionMismatch);
        }

        if (revoked)
        {
            return new SessionInspection(false, SessionFailure.Revoked);
        }

        if (expired)
        {
            return new SessionInspection(false, SessionFailure.Expired);
        }

        return new SessionInspection(true, SessionFailure.None);
    }
}

public sealed record AdminMfaProof(bool ClientClaimsVerified);

public sealed record MfaVerificationResult(bool Accepted, string Reason);

public sealed record MfaChallengeSubmission(bool ClientClaimsVerified, bool Expired, bool CodeMatches);

public enum MfaFailure
{
    NotConfigured,
    Invalid,
    Expired,
    ClientFlagRejected
}

public interface IAdminMfaVerifier
{
    MfaVerificationResult Verify(AdminMfaProof proof);

    MfaChallengeResult CompleteChallenge(MfaChallengeSubmission submission);
}

public sealed record MfaChallengeResult(bool Accepted, MfaFailure Failure, string Reason);

public static class AdminSessionGate
{
    public static bool CanEstablishPrivilegedSession(bool mfaAccepted) => mfaAccepted;
}

public sealed record SessionBoundaryResult(bool Issued, string? Token, string Reason);

public interface IBuildZyncSessionBoundary
{
    SessionBoundaryResult Issue();

    SessionInspection Inspect(long presentedTokenVersion, long currentTokenVersion, bool expired, bool revoked);
}

public sealed record PermissionRequest(
    string? TargetOrganisationId,
    string? TargetProjectId,
    string? ClientSuppliedRole,
    string? TargetUserId = null);

public sealed record PermissionDecision(bool Allowed, string Reason);

public interface IPermissionHook
{
    PermissionDecision Evaluate(ActorContext actor, PermissionRequest request);
}

public sealed class UnconfiguredGoogleOidcClient : IGoogleOidcClient
{
    public GoogleAttemptResult BeginAttempt() =>
        new(false, null, "OIDC redirect, PKCE and token lifetime are OPEN_POLICY. No attempt is stored.");

    public OidcCallbackResult CompleteCallback(OidcCallbackInput input) =>
        new(false, null, OidcFailure.NotConfigured, "State, nonce and PKCE remain server responsibilities and are OPEN_POLICY. No session is issued.");
}

public sealed class UnconfiguredAdminMfaVerifier : IAdminMfaVerifier
{
    public MfaVerificationResult Verify(AdminMfaProof proof) =>
        new(false, "Server-side Admin MFA is not configured. A client-supplied verification flag is not proof.");

    public MfaChallengeResult CompleteChallenge(MfaChallengeSubmission submission)
    {
        if (submission.ClientClaimsVerified)
        {
            return new MfaChallengeResult(false, MfaFailure.ClientFlagRejected, "A client-supplied MFA flag is not proof.");
        }

        if (submission.Expired)
        {
            return new MfaChallengeResult(false, MfaFailure.Expired, "An expired MFA challenge is not accepted.");
        }

        if (!submission.CodeMatches)
        {
            return new MfaChallengeResult(false, MfaFailure.Invalid, "The MFA challenge did not match.");
        }

        return new MfaChallengeResult(false, MfaFailure.NotConfigured, "Server-side Admin MFA is not configured. A matching code does not grant a session.");
    }
}

public sealed class UnconfiguredSessionBoundary : IBuildZyncSessionBoundary
{
    public SessionBoundaryResult Issue() =>
        new(false, null, "No configured session issuer is available. Production session issuance remains disabled pending API, key-management, schema, identity, and deployment review.");

    public SessionInspection Inspect(long presentedTokenVersion, long currentTokenVersion, bool expired, bool revoked) =>
        new(false, SessionFailure.NotConfigured);
}

public sealed class DenyByDefaultPermissionHook : IPermissionHook
{
    public PermissionDecision Evaluate(ActorContext actor, PermissionRequest request)
    {
        if (actor.Role == ActorRole.PlatformAdmin && !actor.MfaVerified)
        {
            return new PermissionDecision(false, "Platform Admin access requires completed server-side MFA.");
        }

        if (!string.IsNullOrWhiteSpace(request.ClientSuppliedRole))
        {
            return new PermissionDecision(false, "A client-supplied role is not authoritative.");
        }

        if (request.TargetOrganisationId is not null
            && !string.Equals(actor.OrganisationId, request.TargetOrganisationId, StringComparison.Ordinal))
        {
            return new PermissionDecision(false, "Cross-organisation access is denied.");
        }

        if (request.TargetUserId is not null
            && !string.Equals(actor.UserId, request.TargetUserId, StringComparison.Ordinal))
        {
            return new PermissionDecision(false, "Another user's identity is not granted by the caller.");
        }

        return new PermissionDecision(false, "Live project assignment is not resolved. Access is denied by default.");
    }
}

public static class SyntheticDevelopmentFixtures
{
    public const string ContractMaturity = "PROVISIONAL";

    public static ActorContext Owner() => new()
    {
        UserId = "fx-owner",
        Role = ActorRole.Owner,
        MfaVerified = false
    };

    public static ActorContext PlatformAdminWithoutMfa() => new()
    {
        UserId = "fx-admin",
        Role = ActorRole.PlatformAdmin,
        MfaVerified = false
    };
}
