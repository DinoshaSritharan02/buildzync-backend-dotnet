using BuildZync.Application.Identity;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Domain.Modules.Identity;

namespace BuildZync.Application.Identity.Admin;

public static class AdminProductionGate
{
    public static readonly bool MfaChannelApproved = false;

    public static readonly bool CredentialPolicyApproved = false;

    public static string Blocker =>
        "Admin password policy, MFA channel, enrollment storage, and recovery are OPEN_POLICY. No privileged session is issued.";
}

public enum AdminSignInCode
{
    MfaRequired,
    NotAdmin,
    AccountBlocked,
    InvalidCredential,
    Throttled,
    ClientFlagRejected
}

public sealed record AdminCredentialCommand(
    string AccountCategory,
    string AccountState,
    bool CredentialMatches,
    int FailedAttempts,
    int AttemptLimit,
    bool ClientClaimsMfaVerified);

public sealed record AdminSignInResult(
    AdminSignInCode Code,
    string PublicReason,
    bool SessionIssued,
    RedactedAuditEvent Audit);

public sealed record RedactedAuditEvent(string Category, string Outcome)
{
    public bool ContainsPresentedSecret => false;
}

public static class AdminAuthenticationRules
{
    public const string PublicRejection = "authentication_rejected";

    public static AdminSignInResult Evaluate(AdminCredentialCommand command)
    {
        if (command.ClientClaimsMfaVerified)
        {
            return Result(AdminSignInCode.ClientFlagRejected, "client_flag_rejected");
        }

        if (!GoogleAuthenticationRules.IsAdminCategory(command.AccountCategory))
        {
            return Result(AdminSignInCode.NotAdmin, PublicRejection);
        }

        if (GoogleAuthenticationRules.IsBlockedAccountState(command.AccountState))
        {
            return Result(AdminSignInCode.AccountBlocked, PublicRejection);
        }

        if (command.AttemptLimit < 1 || command.FailedAttempts >= command.AttemptLimit)
        {
            return Result(AdminSignInCode.Throttled, PublicRejection);
        }

        if (!command.CredentialMatches)
        {
            return Result(AdminSignInCode.InvalidCredential, PublicRejection);
        }

        return new AdminSignInResult(
            AdminSignInCode.MfaRequired,
            "mfa_required",
            false,
            new RedactedAuditEvent("admin_sign_in", "mfa_required"));
    }

    private static AdminSignInResult Result(AdminSignInCode code, string publicReason) =>
        new(code, publicReason, false, new RedactedAuditEvent("admin_sign_in", code.ToString()));
}

public static class MfaChallengeRules
{
    public const string Purpose = "MFA";

    public static MfaChallengeDecision Verify(
        AuthChallenge challenge,
        string boundUserId,
        string presentedCode,
        int attemptLimit,
        DateTimeOffset now,
        bool clientClaimsVerified)
    {
        if (clientClaimsVerified)
        {
            return MfaChallengeDecision.Deny("client_flag_rejected", false);
        }

        if (!string.Equals(challenge.Purpose, Purpose, StringComparison.Ordinal)
            || !string.Equals(challenge.UserId, boundUserId, StringComparison.Ordinal))
        {
            return MfaChallengeDecision.Deny("challenge_binding_rejected", false);
        }

        if (challenge.ConsumedAt is not null)
        {
            return MfaChallengeDecision.Deny("replay", false);
        }

        if (challenge.ExpiresAt <= now)
        {
            return MfaChallengeDecision.Deny("expired", false);
        }

        if (attemptLimit < 1 || challenge.AttemptCount >= attemptLimit)
        {
            return MfaChallengeDecision.Deny("throttled", false);
        }

        var presentedHash = SecretDigest.Sha256Hex(presentedCode);
        if (!SecretDigest.FixedEquals(presentedHash, challenge.SecretHash))
        {
            challenge.AttemptCount++;
            return MfaChallengeDecision.Deny("incorrect_code", false);
        }

        challenge.ConsumedAt = now;
        return new MfaChallengeDecision(
            true,
            "mfa_completed",
            AdminSessionGate.CanEstablishPrivilegedSession(true),
            false,
            new RedactedAuditEvent("admin_mfa", "completed"));
    }
}

public sealed record MfaChallengeDecision(
    bool Accepted,
    string Reason,
    bool PrivilegedBoundarySatisfied,
    bool SessionIssued,
    RedactedAuditEvent Audit)
{
    public static MfaChallengeDecision Deny(string reason, bool privileged) =>
        new(false, reason, privileged, false, new RedactedAuditEvent("admin_mfa", reason));
}
