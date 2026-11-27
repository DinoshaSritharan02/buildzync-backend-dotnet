using System.Security.Cryptography;
using BuildZync.Domain.Modules.Identity;
using Microsoft.IdentityModel.Tokens;

namespace BuildZync.Infrastructure.Identity;

/// <summary>
/// Ephemeral in-memory 3072-bit RSA signing key provider for local development
/// and automated integration tests when explicitly enabled.
/// Never active in unconfigured hosts or production certificate configurations.
/// </summary>
public sealed class DevelopmentBuildZyncSigningKeyProvider : IBuildZyncSigningKeyProvider, IDisposable
{
    public const string DefaultKeyId = "dev-rsa-3072-v1";

    private readonly RSA _rsa;
    private readonly RsaSecurityKey _securityKey;
    private readonly SigningCredentials _signingCredentials;

    public DevelopmentBuildZyncSigningKeyProvider(string? keyId = null)
    {
        _rsa = RSA.Create(BuildZyncAccessTokenPolicy.MinimumRsaKeySizeBits);
        _securityKey = new RsaSecurityKey(_rsa)
        {
            KeyId = string.IsNullOrWhiteSpace(keyId) ? DefaultKeyId : keyId.Trim()
        };
        _signingCredentials = new SigningCredentials(_securityKey, BuildZyncAccessTokenPolicy.SigningAlgorithm);
    }

    public BuildZyncSigningMaterial GetCurrentSigningMaterial() =>
        new(
            _securityKey.KeyId!,
            _signingCredentials,
            BuildZyncAccessTokenPolicy.MinimumRsaKeySizeBits);

    public IReadOnlyCollection<SecurityKey> GetValidationKeys() => [_securityKey];

    public void Dispose() => _rsa.Dispose();
}
