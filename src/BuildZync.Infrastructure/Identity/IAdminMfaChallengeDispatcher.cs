using Microsoft.Extensions.Logging;

namespace BuildZync.Infrastructure.Identity;

public sealed record AdminMfaChallengeDispatch(
    string ChallengeId,
    string UserId,
    string MaskedEmail,
    string OneTimeCode,
    DateTimeOffset ExpiresAt);

public interface IAdminMfaChallengeDispatcher
{
    ValueTask DispatchAsync(AdminMfaChallengeDispatch dispatch, CancellationToken cancellationToken = default);
}

/// <summary>
/// Default MFA challenge dispatcher that never logs plaintext OTP codes or email addresses.
/// </summary>
public sealed class RedactingAdminMfaChallengeDispatcher(
    ILogger<RedactingAdminMfaChallengeDispatcher> logger) : IAdminMfaChallengeDispatcher
{
    public ValueTask DispatchAsync(AdminMfaChallengeDispatch dispatch, CancellationToken cancellationToken = default)
    {
        logger.LogInformation(
            "Issued Admin MFA challenge {ChallengeId} expiring at {ExpiresAt}.",
            dispatch.ChallengeId,
            dispatch.ExpiresAt);
        return ValueTask.CompletedTask;
    }
}
