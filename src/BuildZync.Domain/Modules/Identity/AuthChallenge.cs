namespace BuildZync.Domain.Modules.Identity;

public class AuthChallenge
{
    public required string Id { get; set; }

    public string? UserId { get; set; }

    public required string Purpose { get; set; }

    public required string SecretHash { get; set; }

    public int AttemptCount { get; set; }

    public required DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? ConsumedAt { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }
}
