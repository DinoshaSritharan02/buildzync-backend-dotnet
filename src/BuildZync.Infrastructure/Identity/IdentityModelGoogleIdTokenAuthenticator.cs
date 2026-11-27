using System.Security.Cryptography;
using System.Text.Json;
using BuildZync.Application.Identity.GoogleOidc;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BuildZync.Infrastructure.Identity;

public sealed class IdentityModelGoogleIdTokenAuthenticator : IGoogleIdTokenAuthenticator
{
    private readonly IReadOnlyCollection<string> _allowedIssuers;
    private readonly IReadOnlyCollection<SecurityKey> _signingKeys;
    private readonly IGoogleJwksSigningKeyProvider? _signingKeyProvider;
    private readonly HashSet<string>? _allowedAuthorizedParties;

    public IdentityModelGoogleIdTokenAuthenticator(IReadOnlyCollection<string> allowedIssuers, IReadOnlyCollection<RSA> signingKeys)
    {
        if (allowedIssuers.Count == 0)
        {
            throw new ArgumentException("At least one issuer is required.", nameof(allowedIssuers));
        }

        if (signingKeys.Count == 0 || signingKeys.Any(key => key is null))
        {
            throw new ArgumentException("At least one signing key is required.", nameof(signingKeys));
        }

        if (allowedIssuers.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("A blank issuer cannot enable authentication.", nameof(allowedIssuers));
        }

        _allowedIssuers = allowedIssuers;
        _signingKeys = signingKeys
            .Select(key => (SecurityKey)new RsaSecurityKey(key) { KeyId = GoogleIdTokenFixtureSigner.TestKeyId })
            .ToArray();
    }

    public IdentityModelGoogleIdTokenAuthenticator(
        IReadOnlyCollection<string> allowedIssuers,
        IGoogleJwksSigningKeyProvider signingKeyProvider,
        IReadOnlyCollection<string>? allowedAuthorizedParties = null)
    {
        if (allowedIssuers.Count == 0 || allowedIssuers.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("At least one trusted issuer is required.", nameof(allowedIssuers));
        }

        _allowedIssuers = allowedIssuers;
        _signingKeys = [];
        _signingKeyProvider = signingKeyProvider ?? throw new ArgumentNullException(nameof(signingKeyProvider));
        if (allowedAuthorizedParties is { Count: > 0 })
        {
            _allowedAuthorizedParties = new HashSet<string>(
                allowedAuthorizedParties.Where(v => !string.IsNullOrWhiteSpace(v)),
                StringComparer.Ordinal);
        }
    }

    public GoogleIdTokenValidationResult Validate(string idToken, string expectedAudience, string expectedNonce, DateTimeOffset now)
    {
        if (_signingKeyProvider is not null)
        {
            // Production endpoint calls ValidateAsync. Keep synchronous callers fail-closed.
            return Reject(GoogleIdTokenFailure.SigningKeysUnavailable);
        }

        return ValidateWithKeys(idToken, expectedAudience, expectedNonce, now, _signingKeys);
    }

    public async ValueTask<GoogleIdTokenValidationResult> ValidateAsync(
        string idToken,
        string expectedAudience,
        string expectedNonce,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        if (_signingKeyProvider is null)
        {
            return Validate(idToken, expectedAudience, expectedNonce, now);
        }

        if (string.IsNullOrWhiteSpace(idToken)
            || string.IsNullOrWhiteSpace(expectedAudience)
            || !TryReadAlgorithmAndKeyId(idToken, out var algorithm, out var keyId))
        {
            return Reject(string.IsNullOrWhiteSpace(expectedAudience)
                ? GoogleIdTokenFailure.InvalidAudience
                : GoogleIdTokenFailure.Malformed);
        }

        if (!string.Equals(algorithm, SecurityAlgorithms.RsaSha256, StringComparison.Ordinal))
        {
            return Reject(GoogleIdTokenFailure.UnsupportedAlgorithm);
        }

        if (string.IsNullOrWhiteSpace(keyId))
        {
            return Reject(GoogleIdTokenFailure.InvalidSignature);
        }

        IReadOnlyCollection<SecurityKey> keys;
        try
        {
            keys = await _signingKeyProvider.GetSigningKeysAsync(keyId!, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            // HttpClient timeout is distinct from caller cancellation and is a
            // provider outage, not an unhandled API exception.
            return Reject(GoogleIdTokenFailure.SigningKeysUnavailable);
        }
        catch (Exception exception) when (exception is HttpRequestException
            or JsonException
            or InvalidOperationException
            or FormatException
            or ArgumentException
            or Microsoft.IdentityModel.Tokens.SecurityTokenException)
        {
            return Reject(GoogleIdTokenFailure.SigningKeysUnavailable);
        }

        if (keys.Count == 0)
        {
            return Reject(GoogleIdTokenFailure.InvalidSignature);
        }

        return ValidateWithKeys(idToken, expectedAudience, expectedNonce, now, keys);
    }

    private GoogleIdTokenValidationResult ValidateWithKeys(
        string idToken,
        string expectedAudience,
        string expectedNonce,
        DateTimeOffset now,
        IReadOnlyCollection<SecurityKey> signingKeys)
    {
        if (string.IsNullOrWhiteSpace(idToken))
        {
            return Reject(GoogleIdTokenFailure.Malformed);
        }

        if (string.IsNullOrWhiteSpace(expectedAudience))
        {
            return Reject(GoogleIdTokenFailure.InvalidAudience);
        }

        if (!TryReadAlgorithmAndKeyId(idToken, out var algorithm, out _))
        {
            return Reject(GoogleIdTokenFailure.Malformed);
        }

        if (!string.Equals(algorithm, SecurityAlgorithms.RsaSha256, StringComparison.Ordinal))
        {
            return Reject(GoogleIdTokenFailure.UnsupportedAlgorithm);
        }

        var handler = new JsonWebTokenHandler { MapInboundClaims = false };
        var parameters = new TokenValidationParameters
        {
            ValidIssuers = _allowedIssuers,
            ValidAudience = expectedAudience,
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            IssuerSigningKeys = signingKeys,
            ClockSkew = TimeSpan.Zero,
            LifetimeValidator = (notBefore, expires, _, _) =>
                expires is not null
                && expires.Value.ToUniversalTime() > now.UtcDateTime
                && (notBefore is null || notBefore.Value.ToUniversalTime() <= now.UtcDateTime)
        };

        TokenValidationResult result;
        try
        {
            result = handler.ValidateTokenAsync(idToken, parameters).GetAwaiter().GetResult();
        }
        catch (SecurityTokenException exception)
        {
            return Reject(Map(exception));
        }

        if (!result.IsValid)
        {
            return Reject(Map(result.Exception));
        }

        if (result.SecurityToken is not JsonWebToken jwt)
        {
            return Reject(GoogleIdTokenFailure.Malformed);
        }

        if (!jwt.TryGetPayloadValue<string>("sub", out var subject) || string.IsNullOrWhiteSpace(subject))
        {
            return Reject(GoogleIdTokenFailure.MissingSubject);
        }

        if (!jwt.TryGetPayloadValue<string>("nonce", out var nonce) || !SameSecret(expectedNonce, nonce))
        {
            return Reject(GoogleIdTokenFailure.InvalidNonce);
        }

        if (!TryReadIssuedAt(jwt, out var issuedAt) || issuedAt > now)
        {
            return Reject(GoogleIdTokenFailure.InvalidIssuedAt);
        }

        var audiences = jwt.Audiences.ToArray();
        var hasAuthorizedParty = jwt.TryGetPayloadValue<string>("azp", out var authorizedParty)
            && !string.IsNullOrWhiteSpace(authorizedParty);
        var azpPermitted = !hasAuthorizedParty
            || string.Equals(authorizedParty, expectedAudience, StringComparison.Ordinal)
            || (_allowedAuthorizedParties is not null && _allowedAuthorizedParties.Contains(authorizedParty!));
        if ((audiences.Length > 1 && !hasAuthorizedParty) || !azpPermitted)
        {
            return Reject(GoogleIdTokenFailure.InvalidAudience);
        }

        jwt.TryGetPayloadValue<string>("email", out var email);
        var emailVerified = ReadEmailVerified(jwt);
        if (string.IsNullOrWhiteSpace(jwt.Issuer))
        {
            return Reject(GoogleIdTokenFailure.InvalidIssuer);
        }

        return new GoogleIdTokenValidationResult(
            true,
            new GoogleVerifiedSubject(jwt.Issuer, subject, email, emailVerified),
            GoogleIdTokenFailure.None);
    }

    private static bool TryReadIssuedAt(JsonWebToken jwt, out DateTimeOffset issuedAt)
    {
        issuedAt = default;
        try
        {
            if (jwt.TryGetPayloadValue<long>("iat", out var seconds))
            {
                issuedAt = DateTimeOffset.FromUnixTimeSeconds(seconds);
                return true;
            }

            if (jwt.TryGetPayloadValue<string>("iat", out var text) && long.TryParse(text, out seconds))
            {
                issuedAt = DateTimeOffset.FromUnixTimeSeconds(seconds);
                return true;
            }
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }

        return false;
    }

    private static bool ReadEmailVerified(JsonWebToken jwt)
    {
        if (jwt.TryGetPayloadValue<bool>("email_verified", out var booleanValue))
        {
            return booleanValue;
        }

        return jwt.TryGetPayloadValue<string>("email_verified", out var stringValue)
            && string.Equals(stringValue, "true", StringComparison.OrdinalIgnoreCase);
    }

    private static GoogleIdTokenValidationResult Reject(GoogleIdTokenFailure failure) =>
        new(false, null, failure);

    private static GoogleIdTokenFailure Map(Exception? exception) => exception switch
    {
        SecurityTokenInvalidIssuerException => GoogleIdTokenFailure.InvalidIssuer,
        SecurityTokenInvalidAudienceException => GoogleIdTokenFailure.InvalidAudience,
        SecurityTokenExpiredException => GoogleIdTokenFailure.Expired,
        SecurityTokenInvalidLifetimeException => GoogleIdTokenFailure.Expired,
        SecurityTokenInvalidAlgorithmException => GoogleIdTokenFailure.UnsupportedAlgorithm,
        SecurityTokenInvalidSignatureException => GoogleIdTokenFailure.InvalidSignature,
        _ => GoogleIdTokenFailure.Malformed
    };

    private static bool TryReadAlgorithmAndKeyId(string idToken, out string? algorithm, out string? keyId)
    {
        algorithm = null;
        keyId = null;
        try
        {
            var token = new JsonWebToken(idToken);
            algorithm = token.Alg;
            keyId = token.Kid;
            return !string.IsNullOrWhiteSpace(algorithm);
        }
        catch (Exception exception) when (exception is ArgumentException or SecurityTokenException or FormatException or IndexOutOfRangeException)
        {
            return false;
        }
    }

    private static bool SameSecret(string expected, string? presented)
    {
        if (presented is null)
        {
            return false;
        }

        var left = System.Text.Encoding.UTF8.GetBytes(expected);
        var right = System.Text.Encoding.UTF8.GetBytes(presented);
        if (left.Length == right.Length && CryptographicOperations.FixedTimeEquals(left, right))
        {
            return true;
        }

        var rightHash = System.Text.Encoding.UTF8.GetBytes(Convert.ToHexString(SHA256.HashData(right)));
        return left.Length == rightHash.Length && CryptographicOperations.FixedTimeEquals(left, rightHash);
    }
}

internal static class GoogleIdTokenFixtureSigner
{
    internal const string TestKeyId = "buildzync-test";

    internal static string CreateToken(
        RSA rsa,
        string issuer,
        string audience,
        string? subject,
        string nonce,
        string? email,
        DateTimeOffset issuedAt,
        DateTimeOffset expires,
        DateTimeOffset? notBefore = null,
        bool? emailVerified = null,
        string? authorizedParty = null,
        string keyId = TestKeyId)
    {
        var claims = new Dictionary<string, object>
        {
            ["nonce"] = nonce
        };
        if (!string.IsNullOrWhiteSpace(subject))
        {
            claims["sub"] = subject;
        }

        if (!string.IsNullOrWhiteSpace(email))
        {
            claims["email"] = email;
        }
        if (emailVerified is not null)
        {
            claims["email_verified"] = emailVerified.Value;
        }
        if (!string.IsNullOrWhiteSpace(authorizedParty))
        {
            claims["azp"] = authorizedParty;
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = issuedAt.UtcDateTime,
            NotBefore = (notBefore ?? issuedAt).UtcDateTime,
            Expires = expires.UtcDateTime,
            Claims = claims,
            SigningCredentials = new SigningCredentials(new RsaSecurityKey(rsa) { KeyId = keyId }, SecurityAlgorithms.RsaSha256)
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    internal static string CreateHmacToken(string issuer, string audience, string subject, string nonce, DateTimeOffset issuedAt, DateTimeOffset expires)
    {
        var key = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = issuedAt.UtcDateTime,
            NotBefore = issuedAt.UtcDateTime,
            Expires = expires.UtcDateTime,
            Claims = new Dictionary<string, object>
            {
                ["sub"] = subject,
                ["nonce"] = nonce
            },
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256)
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}
