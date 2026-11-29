using System.Security.Cryptography;
using BuildZync.Application.Identity.GoogleOidc;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.Identity;

namespace BuildZync.IntegrationTests;

[Trait("Stakeholder", "Shared")]
public class GoogleOidcBindingTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 21, 12, 0, 0, TimeSpan.Zero);
    private const string Audience = "test-owner-audience";
    private static readonly TimeSpan FixtureLifetime = TimeSpan.FromMinutes(5);

    [Fact]
    public void Valid_google_subject_binds_the_existing_account_without_a_session()
    {
        using var rsa = RSA.Create(2048);
        var harness = Harness.Create(rsa, new LinkedGoogleAccount("usr_owner_1", "owner@example.com", AccountCategories.ProjectOwner, AccountStates.Active, "PendingReview"), emailTaken: false, subject: "google-subject-1");
        var decision = harness.Exchange();

        Assert.Equal(GoogleBindingOutcome.ExistingAccount, decision.Outcome);
        Assert.Equal(GoogleBindingRejection.None, decision.Rejection);
        Assert.Equal("usr_owner_1", decision.UserId);
        Assert.Equal(AccountCategories.ProjectOwner, decision.AccountCategory);
        Assert.Null(decision.AccessToken);
        Assert.Null(decision.OnboardingTicket);
        Assert.False(decision.SessionIssued);
        Assert.False(decision.OrganisationVerificationChanged);
        Assert.False(decision.ProjectAccessGranted);
        Assert.False(decision.AccountsMerged);
        Assert.Null(OidcLoginAttemptFactory.AuthorizationUrl);
    }

    [Fact]
    public void Invalid_issuer_is_rejected()
    {
        using var rsa = RSA.Create(2048);
        var harness = Harness.Create(rsa, linked: null, emailTaken: false, subject: "google-subject-1");
        var decision = harness.Exchange(issuer: "https://evil.example");

        Assert.Equal(GoogleBindingRejection.InvalidIssuer, decision.Rejection);
        Assert.Null(decision.AccessToken);
        Assert.False(decision.SessionIssued);
    }

    [Fact]
    public void Invalid_audience_is_rejected()
    {
        using var rsa = RSA.Create(2048);
        var harness = Harness.Create(rsa, linked: null, emailTaken: false, subject: "google-subject-1");
        var decision = harness.Exchange(audience: "other-audience");

        Assert.Equal(GoogleBindingRejection.InvalidAudience, decision.Rejection);
        Assert.False(decision.SessionIssued);
    }

    [Fact]
    public void Wrong_authorized_party_is_rejected_even_when_audience_matches()
    {
        using var rsa = RSA.Create(2048);
        var harness = Harness.Create(rsa, linked: null, emailTaken: false, subject: "google-subject-1");
        var decision = harness.Exchange(authorizedParty: "another-google-client.apps.googleusercontent.com");

        Assert.Equal(GoogleBindingRejection.InvalidAudience, decision.Rejection);
        Assert.False(harness.Attempt.Consumed);
    }

    [Fact]
    public void Missing_client_specific_audience_does_not_fall_back_to_another_configured_client()
    {
        var options = new GoogleOidcOptions
        {
            AllowedAudiences = ["generic-owner.apps.googleusercontent.com", "generic-contractor.apps.googleusercontent.com"]
        };

        Assert.Equal(string.Empty, options.ResolveAudience(GoogleClientPlatforms.FlutterOwner));
        Assert.Equal(string.Empty, options.ResolveAudience(GoogleClientPlatforms.AngularContractor));

        options.OwnerFlutterAudience = "owner.apps.googleusercontent.com";
        Assert.Equal("owner.apps.googleusercontent.com", options.ResolveAudience(GoogleClientPlatforms.FlutterOwner));
        Assert.Equal(string.Empty, options.ResolveAudience(GoogleClientPlatforms.AngularContractor));
    }

    [Fact]
    public void Malformed_token_is_rejected_without_throwing()
    {
        using var rsa = RSA.Create(2048);
        var authenticator = new IdentityModelGoogleIdTokenAuthenticator([GoogleOidcIssuers.Accounts], [rsa]);

        var result = authenticator.Validate("not-a-jwt", Audience, "nonce", Now);

        Assert.False(result.Accepted);
        Assert.Equal(GoogleIdTokenFailure.Malformed, result.Failure);
    }

    [Fact]
    public void Verified_email_claim_is_preserved_as_proof_metadata()
    {
        using var rsa = RSA.Create(2048);
        var authenticator = new IdentityModelGoogleIdTokenAuthenticator([GoogleOidcIssuers.Accounts], [rsa]);
        var token = GoogleIdTokenFixtureSigner.CreateToken(
            rsa,
            GoogleOidcIssuers.Accounts,
            Audience,
            "subject",
            "nonce",
            "owner@example.com",
            Now.AddMinutes(-1),
            Now.AddMinutes(4),
            emailVerified: true);

        var result = authenticator.Validate(token, Audience, "nonce", Now);

        Assert.True(result.Accepted);
        Assert.True(result.Subject!.EmailVerified);
    }

    [Fact]
    public void Expired_proof_is_rejected()
    {
        using var rsa = RSA.Create(2048);
        var harness = Harness.Create(rsa, linked: null, emailTaken: false, subject: "google-subject-1");
        var decision = harness.Exchange(expires: Now.AddMinutes(-1));

        Assert.Equal(GoogleBindingRejection.ExpiredProof, decision.Rejection);
        Assert.False(decision.SessionIssued);
    }

    [Fact]
    public void Future_issued_time_is_rejected()
    {
        using var rsa = RSA.Create(2048);
        var harness = Harness.Create(rsa, linked: null, emailTaken: false, subject: "google-subject-1");
        var decision = harness.Exchange(issuedAt: Now.AddMinutes(5), notBefore: Now.AddMinutes(-1), expires: Now.AddMinutes(10));

        Assert.Equal(GoogleBindingRejection.InvalidIssuedAt, decision.Rejection);
    }

    [Fact]
    public void Invalid_nonce_is_rejected()
    {
        using var rsa = RSA.Create(2048);
        var harness = Harness.Create(rsa, linked: null, emailTaken: false, subject: "google-subject-1");
        var decision = harness.Exchange(nonce: "wrong-nonce");

        Assert.Equal(GoogleBindingRejection.InvalidNonce, decision.Rejection);
        Assert.False(harness.Attempt.Consumed);
    }

    [Fact]
    public void Invalid_state_is_rejected_and_does_not_consume_the_attempt()
    {
        using var rsa = RSA.Create(2048);
        var harness = Harness.Create(rsa, new LinkedGoogleAccount("usr_owner_1", "owner@example.com", AccountCategories.ProjectOwner, AccountStates.Active, null), emailTaken: false, subject: "google-subject-1");
        var rejected = harness.Exchange(presentedState: "wrong-state");

        Assert.Equal(GoogleBindingRejection.InvalidState, rejected.Rejection);
        Assert.False(harness.Attempt.Consumed);

        var accepted = harness.Exchange();
        Assert.Equal(GoogleBindingOutcome.ExistingAccount, accepted.Outcome);
        Assert.True(harness.Attempt.Consumed);
    }

    [Fact]
    public void Replayed_attempt_is_rejected()
    {
        using var rsa = RSA.Create(2048);
        var harness = Harness.Create(rsa, new LinkedGoogleAccount("usr_owner_1", "owner@example.com", AccountCategories.ProjectOwner, AccountStates.Active, null), emailTaken: false, subject: "google-subject-1");
        var first = harness.Exchange();
        var second = harness.Exchange();

        Assert.Equal(GoogleBindingOutcome.ExistingAccount, first.Outcome);
        Assert.Equal(GoogleBindingRejection.Replay, second.Rejection);
        Assert.Null(second.AccessToken);
    }

    [Fact]
    public void Replayed_proof_on_a_new_attempt_is_rejected()
    {
        using var rsa = RSA.Create(2048);
        var harness = Harness.Create(rsa, new LinkedGoogleAccount("usr_owner_1", "owner@example.com", AccountCategories.ProjectOwner, AccountStates.Active, null), emailTaken: false, subject: "google-subject-1");
        var firstToken = harness.Token();
        var first = harness.Exchange(token: firstToken);
        var secondAttempt = harness.AddAttempt(harness.Attempt.Nonce);
        var second = harness.Exchange(attempt: secondAttempt, token: firstToken);

        Assert.Equal(GoogleBindingOutcome.ExistingAccount, first.Outcome);
        Assert.Equal(GoogleBindingRejection.Replay, second.Rejection);
    }

    [Fact]
    public void Invalid_signature_is_rejected()
    {
        using var signingKey = RSA.Create(2048);
        using var otherKey = RSA.Create(2048);
        var harness = Harness.Create(otherKey, linked: null, emailTaken: false, subject: "google-subject-1", signingKey: signingKey);
        var decision = harness.Exchange();

        Assert.Equal(GoogleBindingRejection.InvalidSignature, decision.Rejection);
        Assert.False(decision.SessionIssued);
    }

    [Fact]
    public void Missing_subject_is_rejected()
    {
        using var rsa = RSA.Create(2048);
        var harness = Harness.Create(rsa, linked: null, emailTaken: false, subject: "google-subject-1");
        var decision = harness.Exchange(omitSubject: true);

        Assert.Equal(GoogleBindingRejection.MissingSubject, decision.Rejection);
    }

    [Fact]
    public void Malformed_proof_is_rejected()
    {
        using var rsa = RSA.Create(2048);
        var harness = Harness.Create(rsa, linked: null, emailTaken: false, subject: "google-subject-1");
        var decision = harness.Exchange(token: "not-a-jwt");

        Assert.Equal(GoogleBindingRejection.MalformedProof, decision.Rejection);
    }

    [Fact]
    public void Unknown_subject_returns_an_onboarding_ticket_that_is_not_a_session()
    {
        using var rsa = RSA.Create(2048);
        var harness = Harness.Create(rsa, linked: null, emailTaken: false, subject: "new-subject");
        var decision = harness.Exchange(email: "new-owner@example.com");

        Assert.Equal(GoogleBindingOutcome.OnboardingRequired, decision.Outcome);
        Assert.NotNull(decision.OnboardingTicket);
        Assert.Equal("new-subject", decision.OnboardingTicket.Subject);
        Assert.Equal(GoogleOidcIssuers.Accounts, decision.OnboardingTicket.Issuer);
        Assert.Equal(GoogleWireCategories.Owner, decision.OnboardingTicket.RequestedCategory);
        Assert.False(decision.OnboardingTicket.IsAuthenticatedSession);
        Assert.Null(decision.OnboardingTicket.AccessToken);
        Assert.DoesNotContain('.', decision.OnboardingTicket.TicketId);
        Assert.Null(decision.AccessToken);
        Assert.False(decision.SessionIssued);
        Assert.False(decision.OrganisationVerificationChanged);
        Assert.False(decision.ProjectAccessGranted);
        Assert.False(decision.AccountsMerged);
    }

    [Fact]
    public void Email_match_without_the_same_subject_does_not_merge_accounts()
    {
        using var rsa = RSA.Create(2048);
        var harness = Harness.Create(rsa, linked: null, emailTaken: true, subject: "unlinked-subject");
        var decision = harness.Exchange(email: "owner@example.com");

        Assert.Equal(GoogleBindingOutcome.AccountLinkRequired, decision.Outcome);
        Assert.False(decision.AccountsMerged);
        Assert.Null(decision.UserId);
        Assert.Null(decision.OnboardingTicket);
        Assert.Null(decision.AccessToken);
        Assert.False(decision.SessionIssued);
    }

    [Theory]
    [InlineData(AccountStates.Suspended, GoogleBindingRejection.AccountSuspended)]
    [InlineData(AccountStates.Deactivated, GoogleBindingRejection.AccountDeactivated)]
    public void Blocked_account_states_are_rejected(string accountState, GoogleBindingRejection expected)
    {
        using var rsa = RSA.Create(2048);
        var harness = Harness.Create(
            rsa,
            new LinkedGoogleAccount("usr_owner_1", "owner@example.com", AccountCategories.ProjectOwner, accountState, null),
            emailTaken: false,
            subject: "google-subject-1");
        var decision = harness.Exchange();

        Assert.Equal(expected, decision.Rejection);
        Assert.Null(decision.AccessToken);
        Assert.False(decision.SessionIssued);
    }

    [Fact]
    public void Google_authentication_does_not_create_an_admin_session()
    {
        using var rsa = RSA.Create(2048);
        var harness = Harness.Create(
            rsa,
            new LinkedGoogleAccount("usr_adm_1", "admin@example.com", AccountCategories.PlatformAdmin, AccountStates.Active, null),
            emailTaken: false,
            subject: "admin-subject");
        var decision = harness.Exchange();

        Assert.Equal(GoogleBindingRejection.AdminGoogleLoginRejected, decision.Rejection);
        Assert.Null(decision.AccessToken);
        Assert.False(decision.SessionIssued);
        Assert.Null(decision.UserId);
    }

    [Fact]
    public void Site_supervisor_cannot_self_register_through_google()
    {
        Assert.False(OidcLoginAttemptFactory.TryCreate(
            GoogleClientPlatforms.FlutterOwner,
            AccountCategories.SiteSupervisor,
            Audience,
            Now,
            FixtureLifetime,
            out _,
            out var created));
        Assert.Equal(GoogleBindingRejection.SupervisorSelfRegistrationRejected, created);

        using var rsa = RSA.Create(2048);
        var harness = Harness.Create(
            rsa,
            new LinkedGoogleAccount("usr_sup_1", "supervisor@example.com", AccountCategories.SiteSupervisor, AccountStates.Active, null),
            emailTaken: false,
            subject: "supervisor-subject");
        var decision = harness.Exchange();

        Assert.Equal(GoogleBindingRejection.SupervisorSelfRegistrationRejected, decision.Rejection);
        Assert.False(decision.SessionIssued);
    }

    [Fact]
    public void Client_supplied_role_cannot_escalate_the_exchange()
    {
        using var rsa = RSA.Create(2048);
        var harness = Harness.Create(
            rsa,
            new LinkedGoogleAccount("usr_owner_1", "owner@example.com", AccountCategories.ProjectOwner, AccountStates.Active, null),
            emailTaken: false,
            subject: "google-subject-1");
        var decision = harness.Exchange(clientRole: AccountCategories.PlatformAdmin);

        Assert.Equal(GoogleBindingRejection.ClientRoleRejected, decision.Rejection);
        Assert.Null(decision.UserId);
        Assert.False(decision.SessionIssued);
        Assert.False(harness.Attempt.Consumed);
    }

    [Fact]
    public void Authorization_code_flow_is_not_approved()
    {
        using var rsa = RSA.Create(2048);
        var harness = Harness.Create(rsa, linked: null, emailTaken: false, subject: "google-subject-1");
        var decision = harness.Service.Exchange(new GoogleExchangeCommand(
            harness.Attempt.AttemptId,
            harness.Attempt.State,
            harness.Attempt.ClientPlatform,
            null,
            new GooglePresentedProof.AuthorizationCode("code", "verifier", "https://app.example/callback"),
            Now));

        Assert.Equal(GoogleBindingRejection.CodeFlowNotApproved, decision.Rejection);
        Assert.Null(OidcLoginAttemptFactory.AuthorizationUrl);
        Assert.False(harness.Attempt.Consumed);
        Assert.False(decision.SessionIssued);
    }

    [Fact]
    public void One_attempt_can_be_consumed_by_only_one_caller()
    {
        var store = new MemoryStore();
        store.Add(new OidcLoginAttempt
        {
            AttemptId = "attempt-race",
            State = "state",
            Nonce = "nonce",
            ExpectedAudience = Audience,
            ClientPlatform = GoogleClientPlatforms.FlutterOwner,
            RequestedCategory = GoogleWireCategories.Owner,
            ExpiresAt = Now.AddMinutes(5)
        });
        var wins = 0;
        Parallel.For(0, 8, _ =>
        {
            if (store.TryConsume("attempt-race"))
            {
                Interlocked.Increment(ref wins);
            }
        });
        Assert.Equal(1, wins);
    }

    [Fact]
    public void Empty_issuer_or_signing_key_configuration_cannot_construct_an_authenticator()
    {
        using var rsa = RSA.Create(2048);
        Assert.Throws<ArgumentException>(() => new IdentityModelGoogleIdTokenAuthenticator([], [rsa]));
        Assert.Throws<ArgumentException>(() => new IdentityModelGoogleIdTokenAuthenticator([GoogleOidcIssuers.Accounts], []));
        Assert.Throws<ArgumentException>(() => new IdentityModelGoogleIdTokenAuthenticator([" "], [rsa]));
        Assert.Throws<ArgumentException>(() => new IdentityModelGoogleIdTokenAuthenticator([GoogleOidcIssuers.Accounts], [null!]));
    }

    [Fact]
    public void Blank_audience_hmac_and_none_algorithms_are_rejected()
    {
        using var rsa = RSA.Create(2048);
        var authenticator = new IdentityModelGoogleIdTokenAuthenticator([GoogleOidcIssuers.Accounts], [rsa]);
        var now = Now;
        var blankAudience = authenticator.Validate(Signed(rsa), " ", "nonce", now);
        var hmac = authenticator.Validate(
            GoogleIdTokenFixtureSigner.CreateHmacToken(GoogleOidcIssuers.Accounts, Audience, "subject", "nonce", now.AddMinutes(-1), now.AddMinutes(4)),
            Audience,
            "nonce",
            now);
        var none = authenticator.Validate(NoneAlgorithmToken(), Audience, "nonce", now);

        Assert.Equal(GoogleIdTokenFailure.InvalidAudience, blankAudience.Failure);
        Assert.Equal(GoogleIdTokenFailure.UnsupportedAlgorithm, hmac.Failure);
        Assert.False(hmac.Accepted);
        Assert.False(none.Accepted);
        Assert.NotEqual(GoogleIdTokenFailure.None, none.Failure);
    }

    [Fact]
    public void Provider_source_does_not_embed_google_client_credentials()
    {
        var root = FindRepositoryRoot();
        foreach (var relative in new[]
        {
            Path.Combine("src", "BuildZync.Application", "Identity", "GoogleOidc", "GoogleOidcProductionGate.cs"),
            Path.Combine("src", "BuildZync.Application", "Identity", "GoogleOidc", "GoogleOidcBinding.cs"),
            Path.Combine("src", "BuildZync.Infrastructure", "Identity", "IdentityModelGoogleIdTokenAuthenticator.cs")
        })
        {
            var text = File.ReadAllText(Path.Combine(root, relative));
            Assert.DoesNotContain("googleusercontent.com", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("client_secret", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("GOCSPX-", text, StringComparison.Ordinal);
        }
    }

    private static string Signed(RSA rsa) =>
        GoogleIdTokenFixtureSigner.CreateToken(rsa, GoogleOidcIssuers.Accounts, Audience, "subject", "nonce", null, Now.AddMinutes(-1), Now.AddMinutes(4));

    private static string NoneAlgorithmToken()
    {
        static string Encode(string json) =>
            Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        return Encode("{\"alg\":\"none\"}") + "." + Encode("{\"sub\":\"subject\",\"nonce\":\"nonce\"}") + ".";
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "BuildZync.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }

    private sealed class Harness
    {
        private readonly RSA _signingKey;
        private readonly MemoryStore _store;
        private readonly string _subject;
        public required GoogleIdentityBindingService Service { get; init; }
        public required OidcLoginAttempt Attempt { get; init; }

        private Harness(RSA signingKey, MemoryStore store, string subject)
        {
            _signingKey = signingKey;
            _store = store;
            _subject = subject;
        }

        public static Harness Create(RSA validationKey, LinkedGoogleAccount? linked, bool emailTaken, string? subject, RSA? signingKey = null)
        {
            var actualSubject = subject ?? "missing";
            Assert.True(OidcLoginAttemptFactory.TryCreate(
                GoogleClientPlatforms.FlutterOwner,
                GoogleWireCategories.Owner,
                Audience,
                Now,
                FixtureLifetime,
                out var attempt,
                out var rejection));
            Assert.Equal(GoogleBindingRejection.None, rejection);
            var store = new MemoryStore();
            store.Add(attempt!);
            var directory = new FakeDirectory(linked, emailTaken, GoogleOidcIssuers.Accounts, actualSubject);
            var authenticator = new IdentityModelGoogleIdTokenAuthenticator([GoogleOidcIssuers.Accounts, GoogleOidcIssuers.AccountsLegacy], [validationKey]);
            return new Harness(signingKey ?? validationKey, store, actualSubject)
            {
                Service = new GoogleIdentityBindingService(authenticator, store, directory),
                Attempt = attempt!
            };
        }

        public string Token(
            string? issuer = null,
            string? audience = null,
            string? nonce = null,
            string? email = null,
            DateTimeOffset? issuedAt = null,
            DateTimeOffset? expires = null,
            DateTimeOffset? notBefore = null,
            bool includeSubject = true,
            string? authorizedParty = null)
        {
            return GoogleIdTokenFixtureSigner.CreateToken(
                _signingKey,
                issuer ?? GoogleOidcIssuers.Accounts,
                audience ?? Audience,
                includeSubject ? _subject : null,
                nonce ?? Attempt.Nonce,
                email ?? "owner@example.com",
                issuedAt ?? Now.AddMinutes(-1),
                expires ?? Now.AddMinutes(4),
                notBefore,
                authorizedParty: authorizedParty);
        }

        public OidcLoginAttempt AddAttempt(string? nonce = null)
        {
            Assert.True(OidcLoginAttemptFactory.TryCreate(
                GoogleClientPlatforms.FlutterOwner,
                GoogleWireCategories.Owner,
                Audience,
                Now,
                FixtureLifetime,
                out var created,
                out _));
            var attempt = created!;
            if (nonce is not null)
            {
                attempt = new OidcLoginAttempt
                {
                    AttemptId = attempt.AttemptId,
                    State = attempt.State,
                    Nonce = nonce,
                    ClientPlatform = attempt.ClientPlatform,
                    RequestedCategory = attempt.RequestedCategory,
                    ExpectedAudience = attempt.ExpectedAudience,
                    ExpiresAt = attempt.ExpiresAt
                };
            }

            _store.Add(attempt);
            return attempt;
        }

        public GoogleBindingDecision Exchange(
            string? issuer = null,
            string? audience = null,
            string? nonce = null,
            string? email = null,
            DateTimeOffset? issuedAt = null,
            DateTimeOffset? notBefore = null,
            DateTimeOffset? expires = null,
            string? presentedState = null,
            string? token = null,
            string? clientRole = null,
            bool omitSubject = false,
            OidcLoginAttempt? attempt = null,
            string? authorizedParty = null)
        {
            var selected = attempt ?? Attempt;
            var proof = token ?? Token(issuer, audience, nonce, email, issuedAt, expires, notBefore, includeSubject: !omitSubject, authorizedParty: authorizedParty);
            return Service.Exchange(new GoogleExchangeCommand(
                selected.AttemptId,
                presentedState ?? selected.State,
                selected.ClientPlatform,
                clientRole,
                new GooglePresentedProof.IdToken(proof),
                Now));
        }
    }

    private sealed class FakeDirectory(LinkedGoogleAccount? linked, bool emailTaken, string issuer, string subject) : IGoogleIdentityDirectory
    {
        public LinkedGoogleAccount? FindByIssuerAndSubject(string requestedIssuer, string requestedSubject) =>
            linked is not null && requestedIssuer == issuer && requestedSubject == subject ? linked : null;

        public bool EmailIsUsedByUnlinkedAccount(string email, string requestedIssuer, string requestedSubject) =>
            emailTaken && !string.IsNullOrWhiteSpace(email);
    }

    private sealed class MemoryStore : IOidcLoginAttemptStore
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
    }
}
