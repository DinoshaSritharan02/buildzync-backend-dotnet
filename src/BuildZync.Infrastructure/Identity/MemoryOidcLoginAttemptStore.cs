using BuildZync.Application.Identity.GoogleOidc;

namespace BuildZync.Infrastructure.Identity;

public sealed class MemoryOidcLoginAttemptStore : IOidcLoginAttemptStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, OidcLoginAttempt> _attempts = new(StringComparer.Ordinal);
    private readonly HashSet<string> _proofs = new(StringComparer.Ordinal);

    public OidcLoginAttempt? Find(string attemptId)
    {
        lock (_gate)
        {
            return _attempts.GetValueOrDefault(attemptId);
        }
    }

    public void Add(OidcLoginAttempt attempt)
    {
        lock (_gate)
        {
            _attempts[attempt.AttemptId] = attempt;
        }
    }

    public bool TryConsume(string attemptId)
    {
        lock (_gate)
        {
            if (!_attempts.TryGetValue(attemptId, out var attempt) || attempt.Consumed)
            {
                return false;
            }

            attempt.Consumed = true;
            return true;
        }
    }

    public bool TryRememberProof(string proofFingerprint)
    {
        lock (_gate)
        {
            return _proofs.Add(proofFingerprint);
        }
    }

    public bool TryConsumeAtomic(
        string attemptId,
        string proofFingerprint,
        DateTimeOffset now,
        string? verifiedIssuer = null,
        string? verifiedSubject = null,
        string? verifiedEmail = null,
        bool emailVerifiedAtProof = false,
        string? onboardingTicketHash = null,
        DateTimeOffset? ticketExpiresAt = null)
    {
        if (!GoogleOidcIssuers.IsTrusted(verifiedIssuer)
            || string.IsNullOrWhiteSpace(verifiedSubject)
            || verifiedSubject.Length > 255)
        {
            return false;
        }

        lock (_gate)
        {
            if (!_proofs.Add(proofFingerprint) || !TryConsume(attemptId))
            {
                return false;
            }

            return true;
        }
    }
}
