using System.Security.Cryptography;
using BuildZync.Application.Identity.Sessions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BuildZync.Infrastructure.Identity;

internal static class HarnessAccessTokenIssuer
{
    internal static string Issue(
        RSA signingKey,
        string issuer,
        string audience,
        string userId,
        string serverRole,
        int tokenVersion,
        string sessionId,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt)
    {
        if (SessionProductionGate.IssuanceApproved)
        {
            throw new InvalidOperationException("The test-harness issuer cannot run after production session issuance is approved.");
        }

        if (expiresAt <= issuedAt || string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(audience))
        {
            throw new ArgumentException("A harness token requires an explicit issuer, audience, and expiry.");
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = issuedAt.UtcDateTime,
            NotBefore = issuedAt.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            Claims = new Dictionary<string, object>
            {
                ["sub"] = userId,
                ["role"] = serverRole,
                ["tv"] = tokenVersion,
                ["sid"] = sessionId
            },
            SigningCredentials = new SigningCredentials(new RsaSecurityKey(signingKey), SecurityAlgorithms.RsaSha256)
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    internal static HarnessTokenStatus Validate(
        string token,
        RSA signingKey,
        string issuer,
        string audience,
        int currentTokenVersion,
        bool sessionRevoked,
        string accountState,
        DateTimeOffset now)
    {
        if (GoogleAuthenticationRulesBlocked(accountState))
        {
            return HarnessTokenStatus.AccountBlocked;
        }

        if (sessionRevoked)
        {
            return HarnessTokenStatus.Revoked;
        }

        var handler = new JsonWebTokenHandler();
        var result = handler.ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = issuer,
            ValidAudience = audience,
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            IssuerSigningKey = new RsaSecurityKey(signingKey),
            ClockSkew = TimeSpan.Zero,
            LifetimeValidator = (notBefore, expires, _, _) =>
                expires is not null
                && expires.Value.ToUniversalTime() > now.UtcDateTime
                && (notBefore is null || notBefore.Value.ToUniversalTime() <= now.UtcDateTime)
        }).GetAwaiter().GetResult();

        if (!result.IsValid || result.SecurityToken is not JsonWebToken jwt)
        {
            return Map(result.Exception);
        }

        if (jwt.TryGetPayloadValue<int>("tv", out var presentedVersion))
        {
            return presentedVersion == currentTokenVersion ? HarnessTokenStatus.Active : HarnessTokenStatus.TokenVersionMismatch;
        }

        if (jwt.TryGetPayloadValue<long>("tv", out var wideVersion))
        {
            return wideVersion == currentTokenVersion ? HarnessTokenStatus.Active : HarnessTokenStatus.TokenVersionMismatch;
        }

        return HarnessTokenStatus.Malformed;
    }

    private static bool GoogleAuthenticationRulesBlocked(string accountState) =>
        accountState is "Suspended" or "Deactivated";

    private static HarnessTokenStatus Map(Exception? exception) => exception switch
    {
        SecurityTokenInvalidIssuerException => HarnessTokenStatus.InvalidIssuer,
        SecurityTokenInvalidAudienceException => HarnessTokenStatus.InvalidAudience,
        SecurityTokenInvalidSignatureException => HarnessTokenStatus.InvalidSignature,
        SecurityTokenExpiredException or SecurityTokenInvalidLifetimeException => HarnessTokenStatus.Expired,
        _ => HarnessTokenStatus.Malformed
    };
}

internal enum HarnessTokenStatus
{
    Active,
    Expired,
    Revoked,
    InvalidSignature,
    InvalidIssuer,
    InvalidAudience,
    TokenVersionMismatch,
    AccountBlocked,
    Malformed
}
