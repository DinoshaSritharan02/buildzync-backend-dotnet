using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;

namespace BuildZync.Infrastructure.Identity;

public interface IGoogleJwksSigningKeyProvider
{
    Task<IReadOnlyCollection<SecurityKey>> GetSigningKeysAsync(
        string keyId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Retrieves Google's signing keys through its pinned OIDC discovery document.
/// Discovery and JWKS URLs are checked before use to prevent configuration-driven SSRF.
/// </summary>
public sealed class GoogleJwksSigningKeyProvider(HttpClient client)
    : IGoogleJwksSigningKeyProvider, IDisposable
{
    public const string HttpClientName = "BuildZync.GoogleOidc";
    public const string DiscoveryAddress = "https://accounts.google.com/.well-known/openid-configuration";
    public const string ExpectedIssuer = "https://accounts.google.com";
    public const string ExpectedJwksAddress = "https://www.googleapis.com/oauth2/v3/certs";

    private static readonly TimeSpan DefaultCacheDuration = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MaximumCacheDuration = TimeSpan.FromHours(24);
    private static readonly TimeSpan UnknownKeyRefreshInterval = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private IReadOnlyCollection<SecurityKey> _keys = [];
    private DateTimeOffset _expiresAt;
    private DateTimeOffset _lastRefresh;

    public async Task<IReadOnlyCollection<SecurityKey>> GetSigningKeysAsync(
        string keyId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(keyId))
        {
            return [];
        }

        var now = DateTimeOffset.UtcNow;
        if (now < _expiresAt && _keys.Any(key => string.Equals(key.KeyId, keyId, StringComparison.Ordinal)))
        {
            return _keys;
        }

        await _refreshLock.WaitAsync(cancellationToken);
        try
        {
            now = DateTimeOffset.UtcNow;
            if (now < _expiresAt && _keys.Any(key => string.Equals(key.KeyId, keyId, StringComparison.Ordinal)))
            {
                return _keys;
            }

            // A random attacker-controlled kid must not cause an outbound request
            // for every token. Refresh once per interval when the kid is unknown.
            if (_keys.Count > 0 && now - _lastRefresh < UnknownKeyRefreshInterval)
            {
                return [];
            }

            await RefreshAsync(cancellationToken);
            return _keys.Any(key => string.Equals(key.KeyId, keyId, StringComparison.Ordinal))
                ? _keys
                : [];
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        using var discoveryResponse = await client.GetAsync(DiscoveryAddress, cancellationToken);
        discoveryResponse.EnsureSuccessStatusCode();
        var discoveryJson = await discoveryResponse.Content.ReadAsStringAsync(cancellationToken);

        using var discovery = JsonDocument.Parse(discoveryJson);
        var root = discovery.RootElement;
        var issuer = root.TryGetProperty("issuer", out var issuerElement) ? issuerElement.GetString() : null;
        var jwksAddress = root.TryGetProperty("jwks_uri", out var jwksElement) ? jwksElement.GetString() : null;

        if (!string.Equals(issuer, ExpectedIssuer, StringComparison.Ordinal)
            || !string.Equals(jwksAddress, ExpectedJwksAddress, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Google OIDC discovery metadata did not match the pinned issuer and JWKS endpoint.");
        }

        using var jwksResponse = await client.GetAsync(ExpectedJwksAddress, cancellationToken);
        jwksResponse.EnsureSuccessStatusCode();
        var jwksJson = await jwksResponse.Content.ReadAsStringAsync(cancellationToken);

        var keySet = new JsonWebKeySet(jwksJson);
        var signingKeys = keySet.Keys
            .Where(key => string.Equals(key.Kty, "RSA", StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(key.Kid)
                && (key.Use is null || string.Equals(key.Use, "sig", StringComparison.Ordinal))
                && (key.Alg is null || string.Equals(key.Alg, SecurityAlgorithms.RsaSha256, StringComparison.Ordinal)))
            .Cast<SecurityKey>()
            .ToArray();

        if (signingKeys.Length == 0)
        {
            throw new InvalidOperationException("Google OIDC JWKS did not contain supported RSA signing keys.");
        }

        _keys = signingKeys;
        _lastRefresh = DateTimeOffset.UtcNow;
        _expiresAt = _lastRefresh.Add(EffectiveCacheDuration(jwksResponse.Headers.CacheControl));
    }

    private static TimeSpan EffectiveCacheDuration(CacheControlHeaderValue? cacheControl)
    {
        var duration = cacheControl?.MaxAge ?? DefaultCacheDuration;
        if (duration <= TimeSpan.Zero)
        {
            return TimeSpan.FromMinutes(1);
        }

        return duration > MaximumCacheDuration ? MaximumCacheDuration : duration;
    }

    public void Dispose() => client.Dispose();
}
