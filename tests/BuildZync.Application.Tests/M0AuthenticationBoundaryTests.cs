using BuildZync.Application.Abstractions;
using BuildZync.Application.DependencyInjection;
using BuildZync.Application.Identity;
using BuildZync.Domain.Modules.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace BuildZync.Application.Tests;

public class M0AuthenticationBoundaryTests
{
    [Fact]
    public void Google_subject_does_not_issue_a_session_or_merge_accounts_by_email()
    {
        var callback = new UnconfiguredGoogleOidcClient().CompleteCallback(
            new OidcCallbackInput("state", "nonce", "verifier", "https://accounts.google.com", "subject-a"));

        Assert.False(callback.Accepted);
        Assert.Null(callback.SessionToken);
        Assert.Equal(OidcFailure.NotConfigured, callback.Failure);
        Assert.NotEqual(SessionFailure.None, new UnconfiguredSessionBoundary().Inspect(1, 1, false, false).Failure);
        Assert.False(IdentityUniqueness.EmailAloneMergesAccounts());
        Assert.False(IdentityUniqueness.ExternalSubjectIsCanonicalUserId);
        Assert.True(IdentityUniqueness.SameGoogleLink(
            "https://accounts.google.com", "subject-a", "https://accounts.google.com", "subject-a"));
        Assert.False(IdentityUniqueness.SameGoogleLink(
            "https://accounts.google.com", "subject-a", "https://accounts.google.com", "owner@example.com"));
        Assert.False(TenancyBoundary.GoogleSignInCreatesSiteSupervisor);
        Assert.False(TenancyBoundary.OrganisationMembershipGrantsProjectAccess);
        Assert.False(TenancyBoundary.AccountStateIsCompanyVerification);
    }

    [Fact]
    public void Admin_and_supervisor_callers_do_not_receive_an_implicit_session()
    {
        var session = new UnconfiguredSessionBoundary().Issue();
        var clientFlag = new UnconfiguredAdminMfaVerifier().CompleteChallenge(new MfaChallengeSubmission(true, false, true));
        var matchingCode = new UnconfiguredAdminMfaVerifier().CompleteChallenge(new MfaChallengeSubmission(false, false, true));
        var admin = new DenyByDefaultPermissionHook().Evaluate(
            new ActorContext { UserId = "fx-admin", Role = ActorRole.PlatformAdmin, MfaVerified = false },
            new PermissionRequest(null, "project-1", null));
        var supervisor = new DenyByDefaultPermissionHook().Evaluate(
            new ActorContext { UserId = "fx-supervisor", Role = ActorRole.SiteSupervisor, OrganisationId = "org-1", MfaVerified = false },
            new PermissionRequest("org-1", "project-1", null));

        Assert.False(session.Issued);
        Assert.Null(session.Token);
        Assert.Equal(MfaFailure.ClientFlagRejected, clientFlag.Failure);
        Assert.False(clientFlag.Accepted);
        Assert.Equal(MfaFailure.NotConfigured, matchingCode.Failure);
        Assert.False(AdminSessionGate.CanEstablishPrivilegedSession(matchingCode.Accepted));
        Assert.False(admin.Allowed);
        Assert.False(supervisor.Allowed);
    }

    [Fact]
    public void Production_registration_keeps_unconfigured_adapters_and_blocks_synthetic_fixtures()
    {
        var services = new ServiceCollection();
        services.AddBuildZyncApplication();
        var production = new StubHostEnvironment { EnvironmentName = Environments.Production };

        Assert.Throws<InvalidOperationException>(() =>
            services.AddDev2SyntheticActiveFixtures(production, enableSyntheticFixtures: true));
        services.AddDev2SyntheticActiveFixtures(production, enableSyntheticFixtures: false);

        Assert.Equal(typeof(UnconfiguredGoogleOidcClient), RegisteredImplementation(services, typeof(IGoogleOidcClient)));
        Assert.Equal(typeof(UnconfiguredAdminMfaVerifier), RegisteredImplementation(services, typeof(IAdminMfaVerifier)));
        Assert.Equal(typeof(UnconfiguredSessionBoundary), RegisteredImplementation(services, typeof(IBuildZyncSessionBoundary)));
        Assert.Equal(typeof(DenyByDefaultPermissionHook), RegisteredImplementation(services, typeof(IPermissionHook)));
        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(IActiveProjectReadClient));
        Assert.Equal("OPEN_POLICY", GoogleAttemptResult.Maturity);
        Assert.Equal("PROVISIONAL", SyntheticDevelopmentFixtures.ContractMaturity);
    }

    private static Type? RegisteredImplementation(IServiceCollection services, Type serviceType) =>
        Assert.Single(services, descriptor => descriptor.ServiceType == serviceType).ImplementationType;

    private sealed class StubHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "BuildZync.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
