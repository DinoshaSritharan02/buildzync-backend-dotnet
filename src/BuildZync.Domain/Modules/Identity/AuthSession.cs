namespace BuildZync.Domain.Modules.Identity;

public class AuthSession
{
    public required string Id { get; set; }

    public required string UserId { get; set; }

    public required string RefreshTokenHash { get; set; }

    public required string FamilyId { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }

    public required DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? LastUsedAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public string? ClientLabel { get; set; }
}
