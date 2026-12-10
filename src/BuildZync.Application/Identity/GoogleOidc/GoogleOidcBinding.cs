using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BuildZync.Domain.Modules.Identity;

namespace BuildZync.Application.Identity.GoogleOidc;

public static class GoogleOidcIssuers
{
    public const string Accounts = "https://accounts.google.com";

    public const string AccountsLegacy = "accounts.google.com";

    public static bool IsTrusted(string? issuer) =>
        string.Equals(issuer, Accounts, StringComparison.Ordinal)
        || string.Equals(issuer, AccountsLegacy, StringComparison.Ordinal);
}

public enum GoogleBindingOutcome
{
    ExistingAccount,
    OnboardingRequired,
    AccountLinkRequired,
    Rejected
}

public enum GoogleBindingRejection
{
    None,
    AttemptMissing,
    AttemptExpired,
    InvalidState,
    Replay,
    ClientPlatformMismatch,
    InvalidIssuer,
    InvalidAudience,
    ExpiredProof,
    InvalidNonce,
    InvalidSignature,
    UnsupportedAlgorithm,
    MissingSubject,
    InvalidIssuedAt,
    MalformedProof,
    AccountSuspended,
    AccountDeactivated,
    AdminGoogleLoginRejected,
    SupervisorSelfRegistrationRejected,
    ClientRoleRejected,
    UnsupportedCategory,
    CodeFlowNotApproved,
    ProviderUnavailable
}

public sealed record LinkedGoogleAccount(
    string UserId,
    string Email,
    string AccountCategory,
    string AccountState,
    string? OrganisationVerificationState,
    string? FullName = null,
    string? OrganisationId = null);

public interface IGoogleIdentityDirectory
{
    LinkedGoogleAccount? FindByIssuerAndSubject(string issuer, string subject);

    bool EmailIsUsedByUnlinkedAccount(string email, string issuer, string subject);

    LinkedGoogleAccount? TryLinkVerifiedEmailAccount(
        string email,
        string issuer,
        string subject,
        string clientPlatform,
        DateTimeOffset now) => null;

    string? FindAccountStateByEmail(string email) => null;
}

public sealed record OidcLoginAttempt
{
    public required string AttemptId { get; init; }

    public required string State { get; init; }

    public required string Nonce { get; init; }

    public required string ClientPlatform { get; init; }

    public required string RequestedCategory { get; init; }

    public required string ExpectedAudience { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }

    public bool Consumed { get; set; }
}

public interface IOidcLoginAttemptStore
{
    OidcLoginAttempt? Find(string attemptId);

    void Add(OidcLoginAttempt attempt);

    bool TryConsume(string attemptId);

    bool TryRememberProof(string proofFingerprint);

    bool TryConsumeAtomic(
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
        // A consumed attempt must carry identity evidence returned by a
        // successful server-side provider validation. Never synthesize claims.
        if (!GoogleOidcIssuers.IsTrusted(verifiedIssuer)
            || string.IsNullOrWhiteSpace(verifiedSubject)
            || verifiedSubject.Length > 255)
        {
            return false;
        }

        return TryRememberProof(proofFingerprint) && TryConsume(attemptId);
    }
}

public abstract record GooglePresentedProof
{
    public sealed record IdToken(string Token) : GooglePresentedProof;

    public sealed record AuthorizationCode(string Code, string CodeVerifier, string RedirectUri) : GooglePresentedProof;
}

public sealed record GoogleExchangeCommand(
    string AttemptId,
    string? PresentedState,
    string? ClientPlatform,
    string? ClientSuppliedRole,
    GooglePresentedProof Proof,
    DateTimeOffset Now);

public sealed record GoogleVerifiedSubject(
    string Issuer,
    string Subject,
    string? Email,
    bool EmailVerified = false);

public enum GoogleIdTokenFailure
{
    None,
    Malformed,
    InvalidSignature,
    UnsupportedAlgorithm,
    InvalidIssuer,
    InvalidAudience,
    Expired,
    InvalidNonce,
    MissingSubject,
    InvalidIssuedAt,
    SigningKeysUnavailable
}

public sealed record GoogleIdTokenValidationResult(
    bool Accepted,
    GoogleVerifiedSubject? Subject,
    GoogleIdTokenFailure Failure);

public interface IGoogleIdTokenAuthenticator
{
    GoogleIdTokenValidationResult Validate(string idToken, string expectedAudience, string expectedNonce, DateTimeOffset now);

    ValueTask<GoogleIdTokenValidationResult> ValidateAsync(
        string idToken,
        string expectedAudience,
        string expectedNonce,
        DateTimeOffset now,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Validate(idToken, expectedAudience, expectedNonce, now));
}

public sealed record GoogleOnboardingTicket(
    string TicketId,
    string RequestedCategory,
    string Issuer,
    string Subject,
    string? EmailAtProof,
    DateTimeOffset ExpiresAt)
{
    public bool IsAuthenticatedSession => false;

    public string? AccessToken => null;
}

public sealed record GoogleBindingDecision(
    GoogleBindingOutcome Outcome,
    GoogleBindingRejection Rejection,
    string? UserId,
    string? AccountCategory,
    string? AccountState,
    GoogleOnboardingTicket? OnboardingTicket,
    bool SessionIssued,
    bool OrganisationVerificationChanged,
    bool ProjectAccessGranted,
    bool AccountsMerged,
    string? Email = null,
    string? FullName = null,
    string? OrganisationId = null)
{
    public string? AccessToken => null;

    public static GoogleBindingDecision Reject(GoogleBindingRejection rejection) =>
        new(
            GoogleBindingOutcome.Rejected,
            rejection,
            null,
            null,
            null,
            null,
            GoogleAuthenticationRules.GoogleLoginIssuesSession,
            GoogleAuthenticationRules.GoogleLoginChangesOrganisationVerification,
            GoogleAuthenticationRules.GoogleLoginGrantsProjectAccess,
            false,
            null,
            null,
            null);
}

public static class OidcLoginAttemptFactory
{
    public static bool TryCreate(
        string clientPlatform,
        string requestedCategory,
        string expectedAudience,
        DateTimeOffset now,
        TimeSpan lifetime,
        out OidcLoginAttempt? attempt,
        out GoogleBindingRejection rejection)
    {
        attempt = null;
        if (!GoogleAuthenticationRules.IsApprovedClientPlatform(clientPlatform))
        {
            rejection = GoogleBindingRejection.ClientPlatformMismatch;
            return false;
        }

        if (GoogleAuthenticationRules.IsSupervisorSelfRegistration(requestedCategory))
        {
            rejection = GoogleBindingRejection.SupervisorSelfRegistrationRejected;
            return false;
        }

        if (GoogleAuthenticationRules.IsAdminCategory(requestedCategory))
        {
            rejection = GoogleBindingRejection.AdminGoogleLoginRejected;
            return false;
        }

        if (!GoogleAuthenticationRules.IsApprovedSelfServiceCategory(requestedCategory)
            || string.IsNullOrWhiteSpace(expectedAudience)
            || lifetime <= TimeSpan.Zero)
        {
            rejection = GoogleBindingRejection.UnsupportedCategory;
            return false;
        }

        attempt = new OidcLoginAttempt
        {
            AttemptId = "att_" + Guid.NewGuid().ToString("N"),
            State = Secret(),
            Nonce = Secret(),
            ClientPlatform = clientPlatform,
            RequestedCategory = requestedCategory,
            ExpectedAudience = expectedAudience,
            ExpiresAt = now.Add(lifetime)
        };
        rejection = GoogleBindingRejection.None;
        return true;
    }

    public static string? AuthorizationUrl => null;

    private static string Secret()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}

public sealed class GoogleIdentityBindingService
{
    private readonly IGoogleIdTokenAuthenticator _authenticator;
    private readonly IOidcLoginAttemptStore _attempts;
    private readonly IGoogleIdentityDirectory _directory;

    public GoogleIdentityBindingService(
        IGoogleIdTokenAuthenticator authenticator,
        IOidcLoginAttemptStore attempts,
        IGoogleIdentityDirectory directory)
    {
        _authenticator = authenticator;
        _attempts = attempts;
        _directory = directory;
    }

    public GoogleBindingDecision Exchange(GoogleExchangeCommand command)
        => ExchangeAsync(command).GetAwaiter().GetResult();

    public async Task<GoogleBindingDecision> ExchangeAsync(
        GoogleExchangeCommand command,
        CancellationToken cancellationToken = default)
    {
        var attempt = _attempts.Find(command.AttemptId);
        if (attempt is null)
        {
            return GoogleBindingDecision.Reject(GoogleBindingRejection.AttemptMissing);
        }

        if (attempt.Consumed)
        {
            return GoogleBindingDecision.Reject(GoogleBindingRejection.Replay);
        }

        if (command.Now >= attempt.ExpiresAt)
        {
            return GoogleBindingDecision.Reject(GoogleBindingRejection.AttemptExpired);
        }

        if (!GoogleAuthenticationRules.IsApprovedClientPlatform(command.ClientPlatform)
            || !string.Equals(attempt.ClientPlatform, command.ClientPlatform, StringComparison.Ordinal))
        {
            return GoogleBindingDecision.Reject(GoogleBindingRejection.ClientPlatformMismatch);
        }

        if (!SameSecret(attempt.State, command.PresentedState))
        {
            return GoogleBindingDecision.Reject(GoogleBindingRejection.InvalidState);
        }

        if (!string.IsNullOrWhiteSpace(command.ClientSuppliedRole))
        {
            return GoogleBindingDecision.Reject(GoogleBindingRejection.ClientRoleRejected);
        }

        if (GoogleAuthenticationRules.IsSupervisorSelfRegistration(attempt.RequestedCategory))
        {
            return GoogleBindingDecision.Reject(GoogleBindingRejection.SupervisorSelfRegistrationRejected);
        }

        if (GoogleAuthenticationRules.IsAdminCategory(attempt.RequestedCategory))
        {
            return GoogleBindingDecision.Reject(GoogleBindingRejection.AdminGoogleLoginRejected);
        }

        if (!GoogleAuthenticationRules.IsApprovedSelfServiceCategory(attempt.RequestedCategory))
        {
            return GoogleBindingDecision.Reject(GoogleBindingRejection.UnsupportedCategory);
        }

        if (command.Proof is GooglePresentedProof.AuthorizationCode)
        {
            return GoogleBindingDecision.Reject(GoogleBindingRejection.CodeFlowNotApproved);
        }

        if (command.Proof is not GooglePresentedProof.IdToken idToken)
        {
            return GoogleBindingDecision.Reject(GoogleBindingRejection.MalformedProof);
        }

        var fingerprint = Fingerprint(idToken.Token);
        var validation = await _authenticator.ValidateAsync(
            idToken.Token,
            attempt.ExpectedAudience,
            attempt.Nonce,
            command.Now,
            cancellationToken);
        if (!validation.Accepted || validation.Subject is null)
        {
            return GoogleBindingDecision.Reject(Map(validation.Failure));
        }

        var subject = validation.Subject;
        var linked = _directory.FindByIssuerAndSubject(subject.Issuer, subject.Subject);

        if (linked is null
            && subject.EmailVerified
            && !string.IsNullOrWhiteSpace(subject.Email))
        {
            linked = _directory.TryLinkVerifiedEmailAccount(
                subject.Email,
                subject.Issuer,
                subject.Subject,
                attempt.ClientPlatform,
                command.Now);
        }

        if (linked is null)
        {
            if (!string.IsNullOrWhiteSpace(subject.Email))
            {
                var existingState = _directory.FindAccountStateByEmail(subject.Email);
                if (string.Equals(existingState, AccountStates.Suspended, StringComparison.Ordinal))
                {
                    _ = _attempts.TryConsumeAtomic(
                        attempt.AttemptId,
                        fingerprint,
                        command.Now,
                        subject.Issuer,
                        subject.Subject,
                        subject.Email,
                        subject.EmailVerified,
                        null,
                        null);
                    return GoogleBindingDecision.Reject(GoogleBindingRejection.AccountSuspended);
                }

                if (string.Equals(existingState, AccountStates.Deactivated, StringComparison.Ordinal))
                {
                    _ = _attempts.TryConsumeAtomic(
                        attempt.AttemptId,
                        fingerprint,
                        command.Now,
                        subject.Issuer,
                        subject.Subject,
                        subject.Email,
                        subject.EmailVerified,
                        null,
                        null);
                    return GoogleBindingDecision.Reject(GoogleBindingRejection.AccountDeactivated);
                }
            }

            if (!string.IsNullOrWhiteSpace(subject.Email)
                && _directory.EmailIsUsedByUnlinkedAccount(subject.Email, subject.Issuer, subject.Subject))
            {
                if (!_attempts.TryConsumeAtomic(
                    attempt.AttemptId,
                    fingerprint,
                    command.Now,
                    subject.Issuer,
                    subject.Subject,
                    subject.Email,
                    subject.EmailVerified,
                    null,
                    null))
                {
                    return GoogleBindingDecision.Reject(GoogleBindingRejection.Replay);
                }

                return new GoogleBindingDecision(
                    GoogleBindingOutcome.AccountLinkRequired,
                    GoogleBindingRejection.None,
                    null,
                    null,
                    null,
                    null,
                    false,
                    false,
                    false,
                    false);
            }

            var ticketExpiresAt = command.Now.Add(TimeSpan.FromMinutes(15));
            var ticketId = "obt_" + Guid.NewGuid().ToString("N");
            var ticket = new GoogleOnboardingTicket(
                ticketId,
                attempt.RequestedCategory,
                subject.Issuer,
                subject.Subject,
                subject.Email,
                ticketExpiresAt);
            var ticketHash = Fingerprint(ticketId);

            if (!_attempts.TryConsumeAtomic(
                attempt.AttemptId,
                fingerprint,
                command.Now,
                subject.Issuer,
                subject.Subject,
                subject.Email,
                subject.EmailVerified,
                ticketHash,
                ticketExpiresAt))
            {
                return GoogleBindingDecision.Reject(GoogleBindingRejection.Replay);
            }

            return new GoogleBindingDecision(
                GoogleBindingOutcome.OnboardingRequired,
                GoogleBindingRejection.None,
                null,
                null,
                null,
                ticket,
                false,
                false,
                false,
                false);
        }

        if (GoogleAuthenticationRules.IsAdminCategory(linked.AccountCategory))
        {
            _ = _attempts.TryConsumeAtomic(
                attempt.AttemptId,
                fingerprint,
                command.Now,
                subject.Issuer,
                subject.Subject,
                subject.Email,
                subject.EmailVerified,
                null,
                null);
            return GoogleBindingDecision.Reject(GoogleBindingRejection.AdminGoogleLoginRejected);
        }

        if (GoogleAuthenticationRules.IsSupervisorSelfRegistration(linked.AccountCategory))
        {
            _ = _attempts.TryConsumeAtomic(
                attempt.AttemptId,
                fingerprint,
                command.Now,
                subject.Issuer,
                subject.Subject,
                subject.Email,
                subject.EmailVerified,
                null,
                null);
            return GoogleBindingDecision.Reject(GoogleBindingRejection.SupervisorSelfRegistrationRejected);
        }

        if (linked.AccountState == AccountStates.Suspended)
        {
            _ = _attempts.TryConsumeAtomic(
                attempt.AttemptId,
                fingerprint,
                command.Now,
                subject.Issuer,
                subject.Subject,
                subject.Email,
                subject.EmailVerified,
                null,
                null);
            return GoogleBindingDecision.Reject(GoogleBindingRejection.AccountSuspended);
        }

        if (linked.AccountState != AccountStates.Active && linked.AccountState != AccountStates.Pending)
        {
            _ = _attempts.TryConsumeAtomic(
                attempt.AttemptId,
                fingerprint,
                command.Now,
                subject.Issuer,
                subject.Subject,
                subject.Email,
                subject.EmailVerified,
                null,
                null);
            return GoogleBindingDecision.Reject(GoogleBindingRejection.AccountDeactivated);
        }

        if (linked.AccountState == AccountStates.Pending)
        {
            var ticketExpiresAt = command.Now.Add(TimeSpan.FromMinutes(15));
            var ticketId = "obt_" + Guid.NewGuid().ToString("N");
            var ticket = new GoogleOnboardingTicket(
                ticketId,
                attempt.RequestedCategory,
                subject.Issuer,
                subject.Subject,
                subject.Email,
                ticketExpiresAt);
            var ticketHash = Fingerprint(ticketId);

            if (!_attempts.TryConsumeAtomic(
                attempt.AttemptId,
                fingerprint,
                command.Now,
                subject.Issuer,
                subject.Subject,
                subject.Email,
                subject.EmailVerified,
                ticketHash,
                ticketExpiresAt))
            {
                return GoogleBindingDecision.Reject(GoogleBindingRejection.Replay);
            }

            return new GoogleBindingDecision(
                GoogleBindingOutcome.OnboardingRequired,
                GoogleBindingRejection.None,
                linked.UserId,
                linked.AccountCategory,
                linked.AccountState,
                ticket,
                false,
                false,
                false,
                false,
                linked.Email,
                linked.FullName,
                linked.OrganisationId);
        }

        if (!_attempts.TryConsumeAtomic(
            attempt.AttemptId,
            fingerprint,
            command.Now,
            subject.Issuer,
            subject.Subject,
            subject.Email,
            subject.EmailVerified,
            null,
            null))
        {
            return GoogleBindingDecision.Reject(GoogleBindingRejection.Replay);
        }

        return new GoogleBindingDecision(
            GoogleBindingOutcome.ExistingAccount,
            GoogleBindingRejection.None,
            linked.UserId,
            linked.AccountCategory,
            linked.AccountState,
            null,
            false,
            false,
            false,
            false,
            linked.Email,
            linked.FullName,
            linked.OrganisationId);
    }

    private static GoogleBindingRejection Map(GoogleIdTokenFailure failure) => failure switch
    {
        GoogleIdTokenFailure.InvalidIssuer => GoogleBindingRejection.InvalidIssuer,
        GoogleIdTokenFailure.InvalidAudience => GoogleBindingRejection.InvalidAudience,
        GoogleIdTokenFailure.Expired => GoogleBindingRejection.ExpiredProof,
        GoogleIdTokenFailure.InvalidNonce => GoogleBindingRejection.InvalidNonce,
        GoogleIdTokenFailure.InvalidSignature => GoogleBindingRejection.InvalidSignature,
        GoogleIdTokenFailure.UnsupportedAlgorithm => GoogleBindingRejection.UnsupportedAlgorithm,
        GoogleIdTokenFailure.MissingSubject => GoogleBindingRejection.MissingSubject,
        GoogleIdTokenFailure.InvalidIssuedAt => GoogleBindingRejection.InvalidIssuedAt,
        GoogleIdTokenFailure.SigningKeysUnavailable => GoogleBindingRejection.ProviderUnavailable,
        _ => GoogleBindingRejection.MalformedProof
    };

    private static bool SameSecret(string expected, string? presented)
    {
        if (presented is null)
        {
            return false;
        }

        var left = Encoding.UTF8.GetBytes(expected);
        var right = Encoding.UTF8.GetBytes(presented);
        if (left.Length == right.Length && CryptographicOperations.FixedTimeEquals(left, right))
        {
            return true;
        }

        var rightHash = Encoding.UTF8.GetBytes(Convert.ToHexString(SHA256.HashData(right)));
        return left.Length == rightHash.Length && CryptographicOperations.FixedTimeEquals(left, rightHash);
    }

    private static string Fingerprint(string token)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(hash);
    }
}
