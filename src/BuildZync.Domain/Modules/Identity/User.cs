namespace BuildZync.Domain.Modules.Identity;

public class User
{
    public required string Id { get; set; }

    public required string FullName { get; set; }

    public required string Email { get; set; }

    public required string Phone { get; set; }

    public string? PasswordHash { get; set; }

    public bool MustChangePassword { get; set; }

    public required string AccountCategory { get; set; }

    public required string AccountState { get; set; }

    public string? OrganisationId { get; set; }

    public string? Address { get; set; }

    public string? NicNumber { get; set; }

    public string? CidaOwnerId { get; set; }

    public string? AvatarUrl { get; set; }

    public string PreferredLocale { get; set; } = "en";

    public string? TitleLabel { get; set; }

    public bool MfaEnabled { get; set; }

    public int TokenVersion { get; set; } = 1;

    public int FailedLoginAttempts { get; set; }

    public required DateTimeOffset RegisteredAt { get; set; }

    public DateTimeOffset? LastLoginAt { get; set; }
}
