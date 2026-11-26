using System.Security.Cryptography;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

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

    private static TrustedSessionCreationResult Failed(SessionCreationRejection rejection, string reason) =>
        new(false, rejection, null, null, null, null, null, null, reason);
}
