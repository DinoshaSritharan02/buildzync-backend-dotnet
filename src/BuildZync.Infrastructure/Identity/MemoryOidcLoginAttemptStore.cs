using BuildZync.Application.Identity.GoogleOidc;
using BuildZync.Domain.Modules.Identity;

namespace BuildZync.Infrastructure.Identity;

public sealed class MemoryOidcLoginAttemptStore : IOidcLoginAttemptStore
{
    private sealed record StoredTicket(
        string AttemptId,
        string RequestedCategory,
        string ClientPlatform,
        string Issuer,
        string Subject,
        string? Email,
        bool EmailVerified,
        DateTimeOffset ExpiresAt,
        DateTimeOffset? RedeemedAt);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, OidcLoginAttempt> _attempts = new(StringComparer.Ordinal);
    private readonly HashSet<string> _proofs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, StoredTicket> _tickets = new(StringComparer.OrdinalIgnoreCase);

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
            if (!_attempts.TryGetValue(attemptId, out var attempt) || attempt.Consumed)
            {
                return false;
            }

            if (!_proofs.Add(proofFingerprint))
            {
                return false;
            }

            attempt.Consumed = true;
            if (!string.IsNullOrWhiteSpace(onboardingTicketHash))
            {
                _tickets[onboardingTicketHash] = new StoredTicket(
                    attemptId,
                    attempt.RequestedCategory,
                    attempt.ClientPlatform,
                    verifiedIssuer!,
                    verifiedSubject!,
                    verifiedEmail,
                    emailVerifiedAtProof,
                    ticketExpiresAt ?? now.AddMinutes(15),
                    RedeemedAt: null);
            }

            return true;
        }
    }

    public bool TryRedeemOnboardingTicket(
        string onboardingTicketHash,
        DateTimeOffset now,
        out OidcLoginAttemptEntity? attempt)
    {
        attempt = null;
        lock (_gate)
        {
            if (!_tickets.TryGetValue(onboardingTicketHash, out var ticket)
                || ticket.RedeemedAt != null
                || ticket.ExpiresAt <= now)
            {
                return false;
            }

            _tickets[onboardingTicketHash] = ticket with { RedeemedAt = now };
            attempt = new OidcLoginAttemptEntity
            {
                Id = ticket.AttemptId,
                StateHash = "",
                NonceHash = "",
                Audience = "",
                ClientPlatform = ticket.ClientPlatform,
                RequestedCategory = ticket.RequestedCategory,
                ExpiresAt = ticket.ExpiresAt,
                ConsumedAt = now,
                ProofFingerprint = "",
                VerifiedIssuer = ticket.Issuer,
                VerifiedSubject = ticket.Subject,
                VerifiedEmail = ticket.Email,
                EmailVerifiedAtProof = ticket.EmailVerified,
                OnboardingTicketHash = onboardingTicketHash,
                TicketExpiresAt = ticket.ExpiresAt,
                TicketRedeemedAt = now,
                CreatedAt = now
            };
            return true;
        }
    }

    public (GoogleOnboardingTicket Ticket, string ClientPlatform)? FindUnredeemedTicket(string ticketHashOrId, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (!_tickets.TryGetValue(ticketHashOrId, out var ticket)
                || ticket.RedeemedAt != null
                || ticket.ExpiresAt <= now)
            {
                return null;
            }

            return (
                new GoogleOnboardingTicket(
                    ticketHashOrId,
                    ticket.RequestedCategory,
                    ticket.Issuer,
                    ticket.Subject,
                    ticket.Email,
                    ticket.ExpiresAt),
                ticket.ClientPlatform);
        }
    }

    public bool TryRedeemMemoryTicket(string ticketHashOrId, DateTimeOffset now) =>
        TryRedeemOnboardingTicket(ticketHashOrId, now, out _);
}
