namespace BuildZync.Domain.Modules.Identity;

public class OidcLoginAttemptEntity
{
    public required string Id { get; set; }

    public required string StateHash { get; set; }

    public required string NonceHash { get; set; }

    public required string Audience { get; set; }

    public required string ClientPlatform { get; set; }

    public required string RequestedCategory { get; set; }

    public string? CodeChallenge { get; set; }

    public required DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? ConsumedAt { get; set; }

    public string? ProofFingerprint { get; set; }

    public string? VerifiedIssuer { get; set; }

    public string? VerifiedSubject { get; set; }

    public string? VerifiedEmail { get; set; }

    public bool EmailVerifiedAtProof { get; set; }

    public string? OnboardingTicketHash { get; set; }

    public DateTimeOffset? TicketExpiresAt { get; set; }

    public DateTimeOffset? TicketRedeemedAt { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }
}
