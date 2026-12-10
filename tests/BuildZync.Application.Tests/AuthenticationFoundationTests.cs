using BuildZync.Application.DependencyInjection;
using BuildZync.Application.Identity;
using BuildZync.Application.Identity.GoogleOidc;
using BuildZync.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace BuildZync.Application.Tests;

public class AuthenticationFoundationTests
{
    [Fact]
    public void Production_registration_does_not_issue_tokens_or_accept_client_mfa()
    {
        var services = new ServiceCollection();
        services.AddBuildZyncApplication();

        Assert.DoesNotContain(services, descriptor =>
            (descriptor.ImplementationType?.Name.Contains("Fake", StringComparison.Ordinal) ?? false)
            || (descriptor.ServiceType.Name.Contains("Fake", StringComparison.Ordinal)));

        using var provider = services.BuildServiceProvider();
        var session = provider.GetRequiredService<IBuildZyncSessionBoundary>().Issue();
        var mfa = provider.GetRequiredService<IAdminMfaVerifier>().Verify(new AdminMfaProof(true));
        var attempt = provider.GetRequiredService<IGoogleOidcClient>().BeginAttempt();

        Assert.False(session.Issued);
        Assert.Null(session.Token);
        Assert.False(mfa.Accepted);
        Assert.False(attempt.Started);
        Assert.Null(attempt.AttemptId);
        var callback = provider.GetRequiredService<IGoogleOidcClient>().CompleteCallback(new OidcCallbackInput("state", "nonce", "verifier", "issuer", "subject"));
        var challenge = provider.GetRequiredService<IAdminMfaVerifier>().CompleteChallenge(new MfaChallengeSubmission(false, false, true));
        var inspection = provider.GetRequiredService<IBuildZyncSessionBoundary>().Inspect(1, 1, false, false);
        Assert.False(callback.Accepted);
        Assert.Null(callback.SessionToken);
        Assert.Equal(OidcFailure.NotConfigured, callback.Failure);
        Assert.False(challenge.Accepted);
        Assert.Equal(MfaFailure.NotConfigured, challenge.Failure);
        Assert.False(AdminSessionGate.CanEstablishPrivilegedSession(challenge.Accepted));
        Assert.False(inspection.Active);
        Assert.Equal(SessionFailure.NotConfigured, inspection.Failure);
        Assert.False(SyntheticDevelopmentFixtures.PlatformAdminWithoutMfa().MfaVerified);
    }

    [Fact]
    public void Production_registration_does_not_bind_google_identities_or_store_attempts()
    {
        var services = new ServiceCollection();
        services.AddBuildZyncApplication();

        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(IGoogleIdTokenAuthenticator));
        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(IOidcLoginAttemptStore));
        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(GoogleIdentityBindingService));
        Assert.DoesNotContain(services, descriptor => descriptor.ImplementationType == typeof(GoogleIdentityBindingService));

        using var provider = services.BuildServiceProvider();
        Assert.IsType<UnconfiguredGoogleOidcClient>(provider.GetRequiredService<IGoogleOidcClient>());
        var complete = GoogleOidcProductionGate.Assess(
            [GoogleOidcIssuers.Accounts, GoogleOidcIssuers.AccountsLegacy],
            ["host-supplied-audience"],
            signingKeyCount: 1);
        Assert.True(complete.ConfigurationComplete);
        Assert.False(complete.ProductionAuthenticationEnabled);
        Assert.False(GoogleOidcProductionGate.LiveProviderDecisionsApproved);
    }

    [Theory]
    [InlineData(null, "host-supplied-audience", 1, "missing_issuer")]
    [InlineData("", "host-supplied-audience", 1, "missing_issuer")]
    [InlineData("https://evil.example", "host-supplied-audience", 1, "untrusted_issuer")]
    [InlineData("https://accounts.google.com", null, 1, "missing_audience")]
    [InlineData("https://accounts.google.com", " ", 1, "missing_audience")]
    [InlineData("https://accounts.google.com", "host-supplied-audience", 0, "missing_signing_keys")]
    public void Missing_or_untrusted_provider_configuration_cannot_enable_production_authentication(
        string? issuer,
        string? audience,
        int signingKeyCount,
        string blocker)
    {
        var issuers = issuer is null ? null : issuer.Length == 0 ? [] : new[] { issuer };
        var audiences = audience is null ? null : new[] { audience };
        var assessment = GoogleOidcProductionGate.Assess(issuers, audiences, signingKeyCount);

        Assert.False(assessment.ConfigurationComplete);
        Assert.False(assessment.ProductionAuthenticationEnabled);
        Assert.Equal(blocker, assessment.Blocker);
    }

    [Fact]
    public void Application_services_cannot_be_registered_twice()
    {
        var services = new ServiceCollection();
        services.AddBuildZyncApplication();

        var exception = Assert.Throws<InvalidOperationException>(() => services.AddBuildZyncApplication());
        Assert.Contains("already registered", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Permission_hook_denies_client_roles_and_cross_organisation_access()
    {
        var hook = new DenyByDefaultPermissionHook();
        var actor = new ActorContext
        {
            UserId = "user-1",
            Role = ActorRole.ContractorPm,
            OrganisationId = "org-1",
            MfaVerified = false
        };

        var clientRole = hook.Evaluate(actor, new PermissionRequest("org-1", "project-1", "PlatformAdmin"));
        var crossTenant = hook.Evaluate(actor, new PermissionRequest("org-2", "project-1", null));
        var sameOrganisation = hook.Evaluate(actor, new PermissionRequest("org-1", "project-1", null));

        Assert.False(clientRole.Allowed);
        Assert.Contains("client-supplied", clientRole.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.False(crossTenant.Allowed);
        Assert.Contains("Cross-organisation", crossTenant.Reason, StringComparison.Ordinal);
        Assert.False(sameOrganisation.Allowed);
    }

    [Fact]
    public void Authorization_denies_admin_without_mfa_and_confuses_no_roles()
    {
        var hook = new DenyByDefaultPermissionHook();
        var admin = SyntheticDevelopmentFixtures.PlatformAdminWithoutMfa();
        var decision = hook.Evaluate(admin, new PermissionRequest(null, null, null));
        var otherUser = hook.Evaluate(
            new ActorContext { UserId = "user-1", Role = ActorRole.Owner, MfaVerified = false },
            new PermissionRequest(null, "project-1", null, "user-2"));
        var eligible = SessionRules.Evaluate(2, 2, false, false);
        var stale = SessionRules.Evaluate(1, 2, false, false);
        var expired = SessionRules.Evaluate(1, 1, true, false);
        var revoked = SessionRules.Evaluate(1, 1, false, true);
        var mfa = new UnconfiguredAdminMfaVerifier().CompleteChallenge(new MfaChallengeSubmission(false, true, true));

        Assert.False(decision.Allowed);
        Assert.Contains("MFA", decision.Reason, StringComparison.Ordinal);
        Assert.False(otherUser.Allowed);
        Assert.True(eligible.Active);
        Assert.Equal(SessionFailure.TokenVersionMismatch, stale.Failure);
        Assert.Equal(SessionFailure.Expired, expired.Failure);
        Assert.Equal(SessionFailure.Revoked, revoked.Failure);
        Assert.Equal(MfaFailure.Expired, mfa.Failure);
        Assert.False(mfa.Accepted);
        Assert.False(AdminSessionGate.CanEstablishPrivilegedSession(false));
    }

    [Fact]
    public void Money_and_problem_contracts_keep_their_maturity_labels()
    {
        var unpriced = MoneyWireMapper.FromStoredMinorUnits(null);
        var priced = MoneyWireMapper.FromStoredMinorUnits(123456);
        var problem = new ApiProblem
        {
            Title = "Forbidden",
            Status = 403,
            Code = "access_denied",
            TraceId = "trace-1"
        };

        Assert.Null(unpriced.MinorUnits);
        Assert.Equal("123456", priced.MinorUnits);
        Assert.Equal("DESIGN_PROPOSED", MoneyWire.ContractMaturity);
        Assert.Equal("PROVISIONAL", ApiProblem.ContractMaturity);
        Assert.Equal("application/problem+json", ApiProblem.MediaType);
        Assert.Equal(403, problem.Status);
        Assert.Equal("access_denied", problem.Code);
    }
}
