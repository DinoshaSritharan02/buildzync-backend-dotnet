using System.Security.Cryptography;

namespace BuildZync.Infrastructure.Identity;

/// <summary>
/// PBKDF2-SHA256 password hashing and constant-time verification for BuildZync
/// credential accounts (PlatformAdmin and company Staff/PM accounts).
/// Format: pbkdf2-sha256${iterations}${saltBase64}${hashBase64}
/// </summary>
public static class Pbkdf2PasswordHasher
{
    private const string AlgorithmPrefix = "pbkdf2-sha256";
    private const int DefaultIterations = 120_000;
    private const int SaltSizeBytes = 16;
    private const int HashSizeBytes = 32;

    public static string Hash(string password, int iterations = DefaultIterations)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        if (iterations < 10_000)
        {
            throw new ArgumentOutOfRangeException(nameof(iterations), "Iterations must be at least 10000.");
        }

        var salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
        var derived = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, HashSizeBytes);
        return $"{AlgorithmPrefix}${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(derived)}";
    }

    public static bool Verify(string? password, string? encodedHash)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrWhiteSpace(encodedHash))
        {
            return false;
        }

        var parts = encodedHash.Split('$');
        if (parts.Length != 4
            || !string.Equals(parts[0], AlgorithmPrefix, StringComparison.Ordinal)
            || !int.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out var iterations)
            || iterations < 10_000)
        {
            return false;
        }

        byte[] salt;
        byte[] expected;
        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expected = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return false;
        }

        var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}
