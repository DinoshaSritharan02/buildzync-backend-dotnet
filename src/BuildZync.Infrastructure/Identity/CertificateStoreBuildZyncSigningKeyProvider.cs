using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using BuildZync.Domain.Modules.Identity;
using Microsoft.IdentityModel.Tokens;

namespace BuildZync.Infrastructure.Identity;

/// <summary>
/// Reads non-exportable signing certificates from the machine certificate store. The first
/// configured thumbprint is active for signing; following certificates are validation-only
/// overlap keys. No private key material is loaded from application settings or source files.
/// </summary>
public sealed class CertificateStoreBuildZyncSigningKeyProvider : IBuildZyncSigningKeyProvider, IDisposable
{
    private readonly X509Certificate2[] _certificates;
    private readonly int _activeKeySize;

    public CertificateStoreBuildZyncSigningKeyProvider(IEnumerable<string> configuredThumbprints)
    {
        var thumbprints = configuredThumbprints
            .Select(value => value.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant())
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (thumbprints.Length == 0)
        {
            throw new InvalidOperationException("At least one managed JWT signing certificate thumbprint must be configured.");
        }

        using var store = new X509Store(StoreName.My, StoreLocation.LocalMachine);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        var certificates = new List<X509Certificate2>();
        try
        {
            foreach (var thumbprint in thumbprints)
            {
                var certificate = store.Certificates
                    .Find(X509FindType.FindByThumbprint, thumbprint, validOnly: true)
                    .OfType<X509Certificate2>()
                    .SingleOrDefault();
                if (certificate is null)
                {
                    throw new InvalidOperationException("A configured BuildZync JWT certificate is missing or outside its validity period.");
                }

                using var rsa = certificate.GetRSAPrivateKey();
                var publicRsa = certificate.GetRSAPublicKey();
                var size = rsa?.KeySize ?? publicRsa?.KeySize ?? 0;
                publicRsa?.Dispose();
                if (size < BuildZyncAccessTokenPolicy.MinimumRsaKeySizeBits)
                {
                    throw new InvalidOperationException("BuildZync JWT certificates must use RSA keys of at least 3072 bits.");
                }
                if (rsa is null || !HasNonExportablePrivateKey(rsa))
                {
                    throw new InvalidOperationException("BuildZync JWT signing keys must be non-exportable keys from a supported managed Windows key provider.");
                }
                certificates.Add(new X509Certificate2(certificate));
            }

            using var activePrivateKey = certificates[0].GetRSAPrivateKey();
            if (activePrivateKey is null)
            {
                throw new InvalidOperationException("The active BuildZync JWT certificate has no private signing key.");
            }
            _activeKeySize = activePrivateKey.KeySize;
            _certificates = certificates.ToArray();
        }
        catch
        {
            foreach (var certificate in certificates) certificate.Dispose();
            throw;
        }
    }

    public BuildZyncSigningMaterial GetCurrentSigningMaterial()
    {
        var certificate = _certificates[0];
        var key = new X509SecurityKey(certificate) { KeyId = NormalizeThumbprint(certificate) };
        return new BuildZyncSigningMaterial(
            key.KeyId!,
            new SigningCredentials(key, BuildZyncAccessTokenPolicy.SigningAlgorithm),
            _activeKeySize);
    }

    public IReadOnlyCollection<SecurityKey> GetValidationKeys() => _certificates
        .Select(certificate => (SecurityKey)new X509SecurityKey(certificate) { KeyId = NormalizeThumbprint(certificate) })
        .ToArray();

    public void Dispose()
    {
        foreach (var certificate in _certificates) certificate.Dispose();
    }

    private static string NormalizeThumbprint(X509Certificate2 certificate) =>
        certificate.Thumbprint?.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant()
        ?? throw new InvalidOperationException("The BuildZync signing certificate has no thumbprint.");

    internal static bool HasNonExportablePrivateKey(RSA privateKey)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        return privateKey switch
        {
            RSACng cng => (cng.Key.ExportPolicy & (CngExportPolicies.AllowExport
                | CngExportPolicies.AllowPlaintextExport
                | CngExportPolicies.AllowArchiving
                | CngExportPolicies.AllowPlaintextArchiving)) == 0,
            RSACryptoServiceProvider csp => !csp.CspKeyContainerInfo.Exportable,
            _ => false
        };
    }
}
