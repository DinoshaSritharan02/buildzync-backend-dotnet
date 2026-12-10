namespace BuildZync.Domain.Modules.Identity;

public class AuthSession
{
    public required string Id { get; set; }

    public required string UserId { get; set; }

    public required string RefreshTokenHash { get; set; }

    public required string FamilyId { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }

    public required DateTimeOffset ExpiresAt { get; set; }

    /// <summary>Immutable absolute end of this refresh-token family.</summary>
    public required DateTimeOffset FamilyExpiresAt { get; set; }

    /// <summary>Account token version captured when the family was created.</summary>
    public int UserTokenVersion { get; set; } = 1;

    /// <summary>Server-recorded MFA completion; required for platform-admin sessions.</summary>
    public DateTimeOffset? MfaVerifiedAt { get; set; }

    public DateTimeOffset? LastUsedAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public string? ClientLabel { get; set; }
}
