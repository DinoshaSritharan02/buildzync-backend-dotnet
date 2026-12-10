namespace BuildZync.Contracts.Modules.Identity;

public sealed record GoogleAttemptRequest(
    string ClientPlatform,
    string RequestedCategory,
    string? ReturnRoute = null);

public sealed record GoogleAttemptReceipt(
    string AttemptId,
    string State,
    string Nonce,
    DateTimeOffset ExpiresAt,
    string? AuthorizationUrl = null);

public sealed record GoogleProofDto(
    string? IdToken = null,
    string? Code = null,
    string? CodeVerifier = null,
    string? RedirectUri = null);

public sealed record GoogleExchangeRequest(
    string AttemptId,
    string State,
    string ClientPlatform,
    GoogleProofDto Proof,
    bool ReplaceOldestSession = false);

public sealed record GoogleExchangeResult(
    string Outcome,
    object? Session = null,
    string? OnboardingTicket = null,
    DateTimeOffset? ExpiresAt = null,
    string? Email = null,
    string? FullName = null);

public sealed record GoogleClientConfigResponse(
    bool Enabled,
    string? ContractorClientId,
    string? OwnerClientId);

public sealed record GoogleAuthUserDto(
    string Id,
    string Email,
    string FullName,
    string Role,
    string? OrganisationId = null);

public sealed record GoogleAuthSessionDto(
    string AccessToken,
    string? RefreshToken,
    string TokenType,
    DateTimeOffset ExpiresAt,
    string UserId,
    string Email,
    string FullName,
    string UserCategory,
    GoogleAuthUserDto? User = null);
