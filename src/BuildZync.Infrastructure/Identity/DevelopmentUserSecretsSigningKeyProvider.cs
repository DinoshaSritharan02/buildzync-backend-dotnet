using System.Security.Cryptography;
using BuildZync.Application.Identity.Sessions;
using Microsoft.IdentityModel.Tokens;

namespace BuildZync.Infrastructure.Identity;

/// <summary>
/// Development-only RSA signing key provider loaded from local dotnet user-secrets PEM.
/// Never registered in non-Development hosts or when Production certificate store keys are configured.
/// </summary>
public sealed class DevelopmentUserSecretsSigningKeyProvider : IBuildZyncSigningKeyProvider, IDisposable
{
    private readonly RSA _rsa;
    private readonly string _keyId;

    public DevelopmentUserSecretsSigningKeyProvider(string privateKeyPem)
    {
        if (string.IsNullOrWhiteSpace(privateKeyPem))
        {
            throw new InvalidOperationException("Development RSA private key PEM is required.");
        }

        _rsa = RSA.Create();
        try
        {
            var normalizedPem = privateKeyPem.Replace("\\n", "\n", StringComparison.Ordinal).Trim();
            _rsa.ImportFromPem(normalizedPem);
            if (_rsa.KeySize < BuildZyncAccessTokenPolicy.MinimumRsaKeySizeBits)
            {
                throw new InvalidOperationException(
                    $"BuildZync development signing keys must use RSA keys of at least {BuildZyncAccessTokenPolicy.MinimumRsaKeySizeBits} bits.");
            }

            var spki = _rsa.ExportSubjectPublicKeyInfo();
            var hash = SHA256.HashData(spki);
            _keyId = "dev-rsa-" + Convert.ToHexString(hash)[..16].ToLowerInvariant();
        }
        catch
        {
            _rsa.Dispose();
            throw;
        }
    }

    public BuildZyncSigningMaterial GetCurrentSigningMaterial()
    {
        var key = new RsaSecurityKey(_rsa) { KeyId = _keyId };
        return new BuildZyncSigningMaterial(
            _keyId,
            new SigningCredentials(key, BuildZyncAccessTokenPolicy.SigningAlgorithm),
            _rsa.KeySize);
    }

    public IReadOnlyCollection<SecurityKey> GetValidationKeys() =>
        [new RsaSecurityKey(_rsa) { KeyId = _keyId }];

    public void Dispose() => _rsa.Dispose();
}

/// <summary>
/// Explicitly opt-in Development host issuance gate backed by local user-secrets.
/// Leaves static <see cref="SessionProductionGate.IssuanceApproved"/> fail-closed in all assemblies.
/// </summary>
public sealed class DevelopmentConfiguredSessionIssuanceGate(bool isIssuanceApproved) : ISessionIssuanceGate
{
    public bool IsIssuanceApproved { get; } = isIssuanceApproved;
}
