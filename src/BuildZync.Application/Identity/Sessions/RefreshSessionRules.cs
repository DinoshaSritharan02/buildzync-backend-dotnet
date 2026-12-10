using System.Security.Cryptography;
using System.Text;
using BuildZync.Domain.Modules.Identity;

namespace BuildZync.Application.Identity.Sessions;

public static class SessionProductionGate
{
    public static readonly bool IssuanceApproved = false;

    public static string Blocker =>
        "Production session issuance remains disabled pending managed signing-key configuration, typed API publication, required session-schema review, identity/MFA integration, and production deployment approval.";
}

public enum RefreshRejection
{
    None,
    Missing,
    Expired,
    Replayed,
    AccountBlocked,
    TokenVersionMismatch,
    CrossUser,
    LifetimeNotSupplied,
    FamilyExpired
}

public sealed record RefreshRotateCommand(
    string PresentedRefreshToken,
    string UserId,
    string AccountState,
    int PresentedTokenVersion,
    int CurrentTokenVersion,
    DateTimeOffset Now,
    DateTimeOffset ReplacementExpiresAt);

public sealed record RefreshRotateResult(
    bool Rotated,
    string? NewRefreshToken,
    string? FamilyId,
    RefreshRejection Rejection,
    bool FamilyRevoked)
{
    public bool ProductionCredentialIssued => false;
}

public interface IRefreshSessionWorkspace
{
    AuthSession? FindByRefreshHash(string hash);

    void Revoke(AuthSession session, DateTimeOffset at);

    void RevokeFamily(string userId, string familyId, DateTimeOffset at);

    void Add(AuthSession session);

    /// <summary>
    /// Atomically consumes the current active credential and stores its successor.
    /// Implementations must make the conditional consume and successor insert one unit.
    /// </summary>
    bool TryRotateAtomically(AuthSession current, AuthSession replacement, DateTimeOffset at);
}

public static class RefreshSessionRules
{
    public static RefreshRotateResult Rotate(RefreshRotateCommand command, IRefreshSessionWorkspace workspace)
    {
        if (string.IsNullOrWhiteSpace(command.PresentedRefreshToken))
        {
            return Reject(RefreshRejection.Missing);
        }

        var hash = SecretDigest.Sha256Hex(command.PresentedRefreshToken);
        var session = workspace.FindByRefreshHash(hash);
        if (session is null)
        {
            return Reject(RefreshRejection.Missing);
        }

        if (!string.Equals(session.UserId, command.UserId, StringComparison.Ordinal))
        {
            return Reject(RefreshRejection.CrossUser, session.FamilyId);
        }

        // Token version is read from the canonical User row by the caller. Never trust a
        // client-supplied version as authority for an existing refresh-session family.
        if (session.UserTokenVersion != command.CurrentTokenVersion)
        {
            workspace.RevokeFamily(session.UserId, session.FamilyId, command.Now);
            return Reject(RefreshRejection.TokenVersionMismatch, session.FamilyId, familyRevoked: true);
        }

        if (GoogleAuthenticationRules.IsBlockedAccountState(command.AccountState))
        {
            workspace.RevokeFamily(session.UserId, session.FamilyId, command.Now);
            return Reject(RefreshRejection.AccountBlocked, session.FamilyId, familyRevoked: true);
        }

        if (session.RevokedAt is not null)
        {
            workspace.RevokeFamily(session.UserId, session.FamilyId, command.Now);
            return Reject(RefreshRejection.Replayed, session.FamilyId, familyRevoked: true);
        }

        if (session.FamilyExpiresAt <= command.Now)
        {
            return Reject(RefreshRejection.FamilyExpired, session.FamilyId);
        }

        if (session.ExpiresAt <= command.Now)
        {
            return Reject(RefreshRejection.Expired, session.FamilyId);
        }

        var successorExpiry = command.ReplacementExpiresAt < session.FamilyExpiresAt
            ? command.ReplacementExpiresAt
            : session.FamilyExpiresAt;
        if (successorExpiry <= command.Now)
        {
            return Reject(RefreshRejection.LifetimeNotSupplied, session.FamilyId);
        }

        var replacement = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var successor = new AuthSession
        {
            Id = "ses_" + Guid.NewGuid().ToString("N"),
            UserId = session.UserId,
            RefreshTokenHash = SecretDigest.Sha256Hex(replacement),
            FamilyId = session.FamilyId,
            CreatedAt = command.Now,
            ExpiresAt = successorExpiry,
            FamilyExpiresAt = session.FamilyExpiresAt,
            UserTokenVersion = session.UserTokenVersion,
            MfaVerifiedAt = session.MfaVerifiedAt,
            LastUsedAt = command.Now,
            ClientLabel = session.ClientLabel
        };
        if (!workspace.TryRotateAtomically(session, successor, command.Now))
        {
            // Another request may have consumed this token after FindByRefreshHash.
            // Apply the existing replay response only when the persisted row now
            // proves that the credential was consumed.
            var current = workspace.FindByRefreshHash(hash);
            if (current?.RevokedAt is not null)
            {
                workspace.RevokeFamily(session.UserId, session.FamilyId, command.Now);
                return Reject(RefreshRejection.Replayed, session.FamilyId, familyRevoked: true);
            }

            return Reject(RefreshRejection.Missing, session.FamilyId);
        }

        return new RefreshRotateResult(true, replacement, session.FamilyId, RefreshRejection.None, false);
    }

    public static void Logout(string userId, string familyId, DateTimeOffset now, IRefreshSessionWorkspace workspace) =>
        workspace.RevokeFamily(userId, familyId, now);

    private static RefreshRotateResult Reject(RefreshRejection rejection, string? familyId = null, bool familyRevoked = false) =>
        new(false, null, familyId, rejection, familyRevoked);
}

public static class RecoveryChallengeRules
{
    public const string PasswordResetPurpose = "PasswordReset";

    public static ChallengeConsumption Consume(AuthChallenge challenge, string expectedPurpose, string accountState, DateTimeOffset now)
    {
        if (!string.Equals(challenge.Purpose, expectedPurpose, StringComparison.Ordinal))
        {
            return ChallengeConsumption.Rejected("purpose_mismatch");
        }

        if (GoogleAuthenticationRules.IsBlockedAccountState(accountState))
        {
            return ChallengeConsumption.Rejected("account_blocked");
        }

        if (challenge.ConsumedAt is not null)
        {
            return ChallengeConsumption.Rejected("replay");
        }

        if (challenge.ExpiresAt <= now)
        {
            return ChallengeConsumption.Rejected("expired");
        }

        challenge.ConsumedAt = now;
        return new ChallengeConsumption(true, "consumed", false);
    }
}

public sealed record ChallengeConsumption(bool Consumed, string Reason, bool SessionIssued)
{
    public static ChallengeConsumption Rejected(string reason) => new(false, reason, false);
}

public static class SecretDigest
{
    public static string Sha256Hex(string value)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static bool FixedEquals(string left, string right)
    {
        var a = Encoding.UTF8.GetBytes(left);
        var b = Encoding.UTF8.GetBytes(right);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    public static bool MatchesSecretOrSha256Hex(string expected, string? presented)
    {
        if (presented is null)
        {
            return false;
        }

        if (FixedEquals(expected, presented))
        {
            return true;
        }

        var presentedUpperHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(presented)));
        return FixedEquals(expected, presentedUpperHash);
    }
}
