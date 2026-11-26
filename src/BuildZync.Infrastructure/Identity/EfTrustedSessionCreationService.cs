using System.Security.Cryptography;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BuildZync.Infrastructure.Identity;

/// <summary>
/// Application service orchestrating trusted, server-verified session-family creation.
/// Enforces canonical user state, onboarding/eligibility, Admin MFA assurance,
/// concurrency limits via ISessionFamilyWorkspace, and token issuance.
/// </summary>
public sealed class EfTrustedSessionCreationService(
    ISessionFamilyWorkspace familyWorkspace,
    BuildZyncDbContext dbContext,
    BuildZyncAccessTokenIssuer? tokenIssuer = null,
    ISessionIssuanceGate? issuanceGate = null,
    ILogger<EfTrustedSessionCreationService>? logger = null) : ITrustedSessionCreationService
    ISessionIssuanceGate? issuanceGate = null) : ITrustedSessionCreationService
{
    private readonly ISessionIssuanceGate _issuanceGate = issuanceGate ?? new ProductionSessionIssuanceGate();

    public async Task<TrustedSessionCreationResult> CreateSessionAsync(
        TrustedSessionCreationCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (string.IsNullOrWhiteSpace(command.UserId))
        {
            return Failed(SessionCreationRejection.InvalidRequest, "UserId is required.");
        }

        if (!_issuanceGate.IsIssuanceApproved)
        {
            return Failed(SessionCreationRejection.PersistenceFailed, "Session issuance gate is closed in this environment.");
        }

        if (tokenIssuer is null)
        {
            return Failed(SessionCreationRejection.PersistenceFailed, "Access token issuer is unavailable.");
        }

        var user = await dbContext.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(u => u.Id == command.UserId, cancellationToken);

        if (user is null)
        {
            return Failed(SessionCreationRejection.UserNotFound, "User was not found.");
        }

        if (user.AccountState != AccountStates.Active)
        {
            return Failed(SessionCreationRejection.AccountNotActive, "The account is not in an active state.");
        }

        try
        {
            _ = SessionFamilyPolicy.For(user.AccountCategory);
        }
        catch (InvalidOperationException)
        {
            return Failed(SessionCreationRejection.IneligibleCategory, "The account category is not eligible for session creation.");
        }

        DateTimeOffset? mfaVerifiedAt = null;
        if (user.AccountCategory == AccountCategories.PlatformAdmin)
        {
            if (!user.MfaEnabled)
            {
                return Failed(SessionCreationRejection.MfaAssuranceRequired, "Admin account requires MFA to be enabled.");
            }

            if (command.ServerVerifiedMfaAt is not { } verifiedAt)
            {
                return Failed(SessionCreationRejection.MfaAssuranceRequired, "Admin session creation requires server-verified MFA assurance.");
            }

            if (verifiedAt > command.Now || command.Now - verifiedAt > TimeSpan.FromMinutes(5))
            {
                return Failed(SessionCreationRejection.MfaAssuranceExpired, "Admin MFA assurance has expired (maximum 5 minutes).");
            }

            mfaVerifiedAt = verifiedAt;
        }

        // Generate high-entropy refresh credential and hashes
        var rawRefreshToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var refreshTokenHash = SecretDigest.Sha256Hex(rawRefreshToken);
        var familyId = "fam_m102_" + Guid.NewGuid().ToString("N");
        var sessionId = "ses_m102_" + Guid.NewGuid().ToString("N");

        var newFamily = new AuthSession
        {
            Id = sessionId,
            UserId = user.Id,
            FamilyId = familyId,
            RefreshTokenHash = refreshTokenHash,
            CreatedAt = command.Now,
            ExpiresAt = command.Now,
            FamilyExpiresAt = command.Now,
            MfaVerifiedAt = mfaVerifiedAt,
            ClientLabel = command.ClientLabel
        };

        var created = await familyWorkspace.TryCreateFamilyAsync(newFamily, cancellationToken);
        if (!created)
        {
            return Failed(SessionCreationRejection.ActiveFamilyLimitReached, "Session family could not be admitted. Active family limit reached or concurrent conflict.");
        }

        // Issue access token; execute compensating revocation on any failure or post-admission cancellation
        string? accessToken = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var identity = new TrustedSessionIdentity(
                user.Id,
                user.AccountCategory,
                user.AccountState,
                familyId,
                user.AccountCategory != AccountCategories.PlatformAdmin || mfaVerifiedAt is not null);
            var token = tokenIssuer.Issue(identity, command.Now);
            accessToken = token.Value;
            if (string.IsNullOrWhiteSpace(accessToken))
            {
                throw new InvalidOperationException("Token issuer returned an empty access token.");
            }
        }
        catch (OperationCanceledException)
        {
            logger?.LogWarning(
                "Session creation canceled after family admission for user {UserId}, session {SessionId}, family {FamilyId}. Executing compensating revocation.",
                user.Id,
                sessionId,
                familyId);

            await TryRevokeAdmittedFamilyAsync(user.Id, sessionId, familyId, command.Now);
            throw;
        }
        catch (Exception ex)
        {
            logger?.LogError(
                "Token issuance failed for user {UserId}, session {SessionId}, family {FamilyId} with exception type {ExceptionType}.",
                user.Id,
                sessionId,
                familyId,
                ex.GetType().Name);

            var cleanedUp = await TryRevokeAdmittedFamilyAsync(user.Id, sessionId, familyId, command.Now);
            if (!cleanedUp)
            {
                return Failed(
                    SessionCreationRejection.PersistenceFailed,
                    "Token issuance failed and compensating session cleanup also failed.");
            }

            return Failed(
                SessionCreationRejection.PersistenceFailed,
                "Token issuance failed after session family creation.");
        // Issue access token only if issuer is available and issuance gate is approved
        string? accessToken = null;
        if (tokenIssuer is not null && _issuanceGate.IsIssuanceApproved)
        {
            try
            {
                var identity = new TrustedSessionIdentity(
                    user.Id,
                    user.AccountCategory,
                    user.AccountState,
                    familyId,
                    user.AccountCategory != AccountCategories.PlatformAdmin || mfaVerifiedAt is not null);
                var token = tokenIssuer.Issue(identity, command.Now);
                accessToken = token.Value;
            }
            catch (InvalidOperationException)
            {
                // Gate closed or key not ready
            }
        }

        return new TrustedSessionCreationResult(
            Success: true,
            Rejection: SessionCreationRejection.None,
            FamilyId: familyId,
            SessionId: sessionId,
            RawRefreshToken: rawRefreshToken,
            AccessToken: accessToken,
            IdleExpiresAt: newFamily.ExpiresAt,
            FamilyExpiresAt: newFamily.FamilyExpiresAt,
            Reason: null);
    }

    private async Task<bool> TryRevokeAdmittedFamilyAsync(
        string userId,
        string sessionId,
        string familyId,
        DateTimeOffset revokedAt)
    {
        try
        {
            // Use CancellationToken.None so cancellation cannot leave an admitted active family unrevoked
            var familyRows = await dbContext.Set<AuthSession>()
                .Where(s => s.Id == sessionId
                            && s.FamilyId == familyId
                            && s.UserId == userId
                            && s.RevokedAt == null)
                .ToListAsync(CancellationToken.None);

            foreach (var row in familyRows)
            {
                row.RevokedAt = revokedAt;
            }

            if (familyRows.Count > 0)
            {
                await dbContext.SaveChangesAsync(CancellationToken.None);
            }

            return true;
        }
        catch (Exception cleanupEx)
        {
            logger?.LogError(
                "Compensating revocation failed for user {UserId}, session {SessionId}, family {FamilyId} with exception type {ExceptionType}.",
                userId,
                sessionId,
                familyId,
                cleanupEx.GetType().Name);

            return false;
        }
    }

    private static TrustedSessionCreationResult Failed(SessionCreationRejection rejection, string reason) =>
        new(false, rejection, null, null, null, null, null, null, reason);
}
