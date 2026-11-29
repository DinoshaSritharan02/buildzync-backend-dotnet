using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using BuildZync.Api;
using BuildZync.Api.Authentication;
using BuildZync.Application.Identity.GoogleOidc;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Contracts.Modules.Identity;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;

namespace BuildZync.IntegrationTests;

[Trait("Stakeholder", "Shared")]
public class GoogleAuthEndpointTests : IDisposable
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";
    private const string TestIssuer = "https://accounts.google.com";
    private const string OwnerAudience = "flutter-owner-client-id.apps.googleusercontent.com";
    private const string ContractorAudience = "angular-contractor-client-id.apps.googleusercontent.com";

    private sealed class TestHostSessionIssuanceGate : ISessionIssuanceGate
    {
        public bool IsIssuanceApproved => true;
    }

    private sealed class StaticTestKeyProvider(RSA rsa) : IBuildZyncSigningKeyProvider
    {
        public BuildZyncSigningMaterial GetCurrentSigningMaterial() =>
            new("test-key-id", new SigningCredentials(new RsaSecurityKey(rsa) { KeyId = "test-key-id" }, SecurityAlgorithms.RsaSha256), rsa.KeySize);

        public IReadOnlyCollection<SecurityKey> GetValidationKeys() =>
            [new RsaSecurityKey(rsa) { KeyId = "test-key-id" }];
    }

    private readonly RSA _rsa = RSA.Create(2048);
    private readonly RSA _sessionRsa = RSA.Create(3072);
    private readonly RSA _untrustedRsa = RSA.Create(2048);
    private readonly TestGoogleIdentityDirectory _directory = new();

    public void Dispose()
    {
        _rsa.Dispose();
        _sessionRsa.Dispose();
        _untrustedRsa.Dispose();
    }

    private WebApplicationFactory<Program> CreateFactory(bool enableIssuance = true, BuildZyncDbContext? externalDb = null)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnectionString);
            builder.UseSetting("BuildZync:GoogleOidc:Issuer", TestIssuer);
            builder.UseSetting("BuildZync:GoogleOidc:OwnerFlutterAudience", OwnerAudience);
            builder.UseSetting("BuildZync:GoogleOidc:ContractorAngularAudience", ContractorAudience);
            builder.UseSetting("BuildZync:GoogleOidc:UseInMemoryAttemptStore", "true");

            builder.ConfigureTestServices(services =>
            {
                // Register test authenticator with trusted RSA key
                services.RemoveAll<IGoogleIdTokenAuthenticator>();
                services.AddSingleton<IGoogleIdTokenAuthenticator>(
                    new IdentityModelGoogleIdTokenAuthenticator([TestIssuer], [_rsa]));
                
                // Register mock directory for testing
                services.RemoveAll<IGoogleIdentityDirectory>();
                services.AddSingleton<IGoogleIdentityDirectory>(_directory);

                if (enableIssuance)
                {
                    if (externalDb is not null)
                    {
                        services.RemoveAll<BuildZyncDbContext>();
                        services.AddSingleton(externalDb);
                    }
                    var issuanceGate = new TestHostSessionIssuanceGate();
                    services.RemoveAll<ISessionIssuanceGate>();
                    services.AddSingleton<ISessionIssuanceGate>(issuanceGate);
                    var keyProvider = new StaticTestKeyProvider(_sessionRsa);
                    services.RemoveAll<IBuildZyncSigningKeyProvider>();
                    services.AddSingleton<IBuildZyncSigningKeyProvider>(keyProvider);
                    var tokenIssuer = new BuildZyncAccessTokenIssuer("https://auth.buildzync.test", keyProvider, issuanceGate);
                    services.RemoveAll<BuildZyncAccessTokenIssuer>();
                    services.AddSingleton(tokenIssuer);
                    services.RemoveAll<ISessionFamilyWorkspace>();
                    services.AddScoped<ISessionFamilyWorkspace, EfSessionFamilyWorkspace>();
                    services.RemoveAll<ITrustedSessionCreationService>();
                    services.AddScoped<ITrustedSessionCreationService>(sp =>
                        new EfTrustedSessionCreationService(
                            sp.GetRequiredService<ISessionFamilyWorkspace>(),
                            sp.GetRequiredService<BuildZyncDbContext>(),
                            tokenIssuer,
                            issuanceGate));
                }
            });
        });
    }

    [Fact]
    public async Task CreateAttempt_WithValidOwnerRequest_Returns201Created_WithReceipt()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var request = new GoogleAttemptRequest(
            ClientPlatform: "FlutterOwner",
            RequestedCategory: "OWNER",
            ReturnRoute: "/owner/projects");

        var response = await client.PostAsJsonAsync("/v1/auth/google/attempts", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var receipt = await response.Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        Assert.NotNull(receipt);
        Assert.False(string.IsNullOrWhiteSpace(receipt.AttemptId));
        Assert.False(string.IsNullOrWhiteSpace(receipt.State));
        Assert.False(string.IsNullOrWhiteSpace(receipt.Nonce));
        Assert.True(receipt.ExpiresAt > DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task CreateAttempt_WithInvalidPlatform_Returns400BadRequest()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var request = new GoogleAttemptRequest(
            ClientPlatform: "InvalidPlatform",
            RequestedCategory: "OWNER");

        var response = await client.PostAsJsonAsync("/v1/auth/google/attempts", request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateAttempt_WithAdminCategory_Returns400BadRequest()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var request = new GoogleAttemptRequest(
            ClientPlatform: "FlutterOwner",
            RequestedCategory: "ADMIN");

        var response = await client.PostAsJsonAsync("/v1/auth/google/attempts", request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Exchange_WithInvalidAttemptId_Returns400BadRequest()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var request = new GoogleExchangeRequest(
            AttemptId: "unknown-attempt-id",
            State: "any-state",
            ClientPlatform: "FlutterOwner",
            Proof: new GoogleProofDto(IdToken: "sample-token"));

        var response = await client.PostAsJsonAsync("/v1/auth/google/exchange", request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Exchange_WithMismatchedState_Returns400BadRequest()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        // 1. Create valid attempt
        var createResponse = await client.PostAsJsonAsync("/v1/auth/google/attempts",
            new GoogleAttemptRequest("FlutterOwner", "OWNER"));
        var receipt = await createResponse.Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        Assert.NotNull(receipt);

        // 2. Exchange with wrong state
        var request = new GoogleExchangeRequest(
            AttemptId: receipt.AttemptId,
            State: "wrong-state-value",
            ClientPlatform: "FlutterOwner",
            Proof: new GoogleProofDto(IdToken: "sample-token"));

        var response = await client.PostAsJsonAsync("/v1/auth/google/exchange", request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Exchange_WithAuthorizationCode_Returns403Forbidden_CodeFlowNotApproved()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        // 1. Create valid attempt
        var createResponse = await client.PostAsJsonAsync("/v1/auth/google/attempts",
            new GoogleAttemptRequest("FlutterOwner", "OWNER"));
        var receipt = await createResponse.Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        Assert.NotNull(receipt);

        // 2. Exchange with code proof
        var request = new GoogleExchangeRequest(
            AttemptId: receipt.AttemptId,
            State: receipt.State,
            ClientPlatform: "FlutterOwner",
            Proof: new GoogleProofDto(Code: "sample-authorization-code"));

        var response = await client.PostAsJsonAsync("/v1/auth/google/exchange", request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Exchange_RejectsRequestContainingBothTokenAndCodeProofWithoutEchoingEither()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var createResponse = await client.PostAsJsonAsync(
            "/v1/auth/google/attempts",
            new GoogleAttemptRequest("FlutterOwner", "OWNER"));
        var receipt = await createResponse.Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        Assert.NotNull(receipt);

        const string tokenMarker = "raw-id-token-must-not-be-echoed";
        const string codeMarker = "raw-code-must-not-be-echoed";
        var request = new GoogleExchangeRequest(
            receipt.AttemptId,
            receipt.State,
            "FlutterOwner",
            new GoogleProofDto(IdToken: tokenMarker, Code: codeMarker));

        var response = await client.PostAsJsonAsync("/v1/auth/google/exchange", request);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain(tokenMarker, body, StringComparison.Ordinal);
        Assert.DoesNotContain(codeMarker, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Exchange_WithValidIdToken_ForNewUser_Returns200OK_OnboardingRequired()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        // 1. Create attempt
        var createResponse = await client.PostAsJsonAsync("/v1/auth/google/attempts",
            new GoogleAttemptRequest("FlutterOwner", "OWNER"));
        var receipt = await createResponse.Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        Assert.NotNull(receipt);

        // 2. Generate valid RSA-signed token for new subject
        var now = DateTimeOffset.UtcNow;
        var token = GoogleIdTokenFixtureSigner.CreateToken(
            _rsa,
            issuer: TestIssuer,
            audience: OwnerAudience,
            subject: "new-google-user-sub-123",
            nonce: receipt.Nonce,
            email: "newuser@example.com",
            issuedAt: now.AddSeconds(-5),
            expires: now.AddMinutes(10));

        // 3. Exchange
        var exchangeRequest = new GoogleExchangeRequest(
            AttemptId: receipt.AttemptId,
            State: receipt.State,
            ClientPlatform: "FlutterOwner",
            Proof: new GoogleProofDto(IdToken: token));

        var response = await client.PostAsJsonAsync("/v1/auth/google/exchange", exchangeRequest);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"Exchange failed with status {response.StatusCode}: {body}");

        var result = await response.Content.ReadFromJsonAsync<GoogleExchangeResult>();
        Assert.NotNull(result);
        Assert.Equal("OnboardingRequired", result.Outcome);
        Assert.Null(result.Session);
        Assert.NotNull(result.OnboardingTicket);
        Assert.False(string.IsNullOrWhiteSpace(result.OnboardingTicket));
    }

    [Fact]
    public async Task Exchange_WithValidIdToken_ForExistingUser_Returns200OK_Authenticated()
    {
        var options = new DbContextOptionsBuilder<BuildZyncDbContext>()
            .UseInMemoryDatabase("GoogleAuthEndpointDb_" + Guid.NewGuid().ToString("N"))
            .Options;
        await using var db = new BuildZyncDbContext(options);
        db.Users.Add(new User
        {
            Id = "usr_test_existing",
            FullName = "Existing User",
            Email = "existing@example.com",
            Phone = "+94771234567",
            AccountCategory = AccountCategories.ProjectOwner,
            AccountState = AccountStates.Active,
            RegisteredAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        await using var factory = CreateFactory(enableIssuance: true, externalDb: db);
        using var client = factory.CreateClient();

        // Seed existing account in test directory
        _directory.LinkedAccounts[("https://accounts.google.com", "existing-user-sub-456")] =
            new LinkedGoogleAccount("usr_test_existing", "existing@example.com", AccountCategories.ProjectOwner, AccountStates.Active, "Verified", "Existing User");

        // 1. Create attempt
        var createResponse = await client.PostAsJsonAsync("/v1/auth/google/attempts",
            new GoogleAttemptRequest("FlutterOwner", "OWNER"));
        var receipt = await createResponse.Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        Assert.NotNull(receipt);

        // 2. Generate valid RSA-signed token for existing subject
        var now = DateTimeOffset.UtcNow;
        var token = GoogleIdTokenFixtureSigner.CreateToken(
            _rsa,
            issuer: TestIssuer,
            audience: OwnerAudience,
            subject: "existing-user-sub-456",
            nonce: receipt.Nonce,
            email: "existing@example.com",
            issuedAt: now.AddSeconds(-5),
            expires: now.AddMinutes(10));

        // 3. Exchange
        var exchangeRequest = new GoogleExchangeRequest(
            AttemptId: receipt.AttemptId,
            State: receipt.State,
            ClientPlatform: "FlutterOwner",
            Proof: new GoogleProofDto(IdToken: token));

        var response = await client.PostAsJsonAsync("/v1/auth/google/exchange", exchangeRequest);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"Exchange failed with status {response.StatusCode}: {body}");

        var result = await response.Content.ReadFromJsonAsync<GoogleExchangeResult>();
        Assert.NotNull(result);
        Assert.Equal("Authenticated", result.Outcome);
        Assert.NotNull(result.Session);
        Assert.Null(result.OnboardingTicket);
    }

    [Fact]
    public async Task Exchange_WhenIssuanceGateClosed_Returns503ServiceUnavailable()
    {
        await using var factory = CreateFactory(enableIssuance: false);
        using var client = factory.CreateClient();

        _directory.LinkedAccounts[("https://accounts.google.com", "existing-user-sub-456")] =
            new LinkedGoogleAccount("usr_test_existing", "existing@example.com", AccountCategories.ProjectOwner, AccountStates.Active, "Verified", "Existing User");

        var createResponse = await client.PostAsJsonAsync("/v1/auth/google/attempts",
            new GoogleAttemptRequest("FlutterOwner", "OWNER"));
        var receipt = await createResponse.Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        Assert.NotNull(receipt);

        var now = DateTimeOffset.UtcNow;
        var token = GoogleIdTokenFixtureSigner.CreateToken(
            _rsa,
            issuer: TestIssuer,
            audience: OwnerAudience,
            subject: "existing-user-sub-456",
            nonce: receipt.Nonce,
            email: "existing@example.com",
            issuedAt: now.AddSeconds(-5),
            expires: now.AddMinutes(10));

        var exchangeRequest = new GoogleExchangeRequest(
            AttemptId: receipt.AttemptId,
            State: receipt.State,
            ClientPlatform: "FlutterOwner",
            Proof: new GoogleProofDto(IdToken: token));

        var response = await client.PostAsJsonAsync("/v1/auth/google/exchange", exchangeRequest);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Exchange_WithUntrustedSignature_Returns401Unauthorized()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        // 1. Create attempt
        var createResponse = await client.PostAsJsonAsync("/v1/auth/google/attempts",
            new GoogleAttemptRequest("FlutterOwner", "OWNER"));
        var receipt = await createResponse.Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        Assert.NotNull(receipt);

        // 2. Sign token with untrusted RSA key
        var now = DateTimeOffset.UtcNow;
        var token = GoogleIdTokenFixtureSigner.CreateToken(
            _untrustedRsa,
            issuer: TestIssuer,
            audience: OwnerAudience,
            subject: "hacker-user-sub",
            nonce: receipt.Nonce,
            email: "hacker@example.com",
            issuedAt: now.AddSeconds(-5),
            expires: now.AddMinutes(10));

        // 3. Exchange
        var exchangeRequest = new GoogleExchangeRequest(
            AttemptId: receipt.AttemptId,
            State: receipt.State,
            ClientPlatform: "FlutterOwner",
            Proof: new GoogleProofDto(IdToken: token));

        var response = await client.PostAsJsonAsync("/v1/auth/google/exchange", exchangeRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Exchange_ReplayedAttempt_Returns400BadRequest()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        // 1. Create attempt
        var createResponse = await client.PostAsJsonAsync("/v1/auth/google/attempts",
            new GoogleAttemptRequest("FlutterOwner", "OWNER"));
        var receipt = await createResponse.Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        Assert.NotNull(receipt);

        // 2. Generate valid RSA token
        var now = DateTimeOffset.UtcNow;
        var token = GoogleIdTokenFixtureSigner.CreateToken(
            _rsa,
            issuer: TestIssuer,
            audience: OwnerAudience,
            subject: "replay-test-sub",
            nonce: receipt.Nonce,
            email: "replay@example.com",
            issuedAt: now.AddSeconds(-5),
            expires: now.AddMinutes(10));

        var exchangeRequest = new GoogleExchangeRequest(
            AttemptId: receipt.AttemptId,
            State: receipt.State,
            ClientPlatform: "FlutterOwner",
            Proof: new GoogleProofDto(IdToken: token));

        // First exchange succeeds
        var firstResponse = await client.PostAsJsonAsync("/v1/auth/google/exchange", exchangeRequest);
        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);

        // Second exchange on consumed attempt must fail
        var secondResponse = await client.PostAsJsonAsync("/v1/auth/google/exchange", exchangeRequest);
        Assert.Equal(HttpStatusCode.BadRequest, secondResponse.StatusCode);
    }

    [Fact]
    public async Task GetClientConfig_WhenLocalDevLiveGoogleEnabled_ReturnsClientIds()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnectionString);
            builder.UseSetting("BuildZync:GoogleOidc:Issuer", TestIssuer);
            builder.UseSetting("BuildZync:GoogleOidc:OwnerFlutterAudience", OwnerAudience);
            builder.UseSetting("BuildZync:GoogleOidc:ContractorAngularAudience", ContractorAudience);
            builder.UseSetting("BuildZync:LocalDev:EnableLiveGoogleOidc", "true");
        });
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/v1/auth/google/config");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var config = await response.Content.ReadFromJsonAsync<GoogleClientConfigResponse>();
        Assert.NotNull(config);
        Assert.True(config.Enabled);
        Assert.Equal(ContractorAudience, config.ContractorClientId);
        Assert.Equal(OwnerAudience, config.OwnerClientId);
    }

    [Fact]
    public async Task Exchange_ValidTokenForUnlinkedUser_IncludesEmailInOnboardingResult()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var createResponse = await client.PostAsJsonAsync("/v1/auth/google/attempts",
            new GoogleAttemptRequest("AngularContractor", "CONTRACTOR_PM"));
        var receipt = await createResponse.Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        Assert.NotNull(receipt);

        var now = DateTimeOffset.UtcNow;
        var token = GoogleIdTokenFixtureSigner.CreateToken(
            _rsa,
            issuer: TestIssuer,
            audience: ContractorAudience,
            subject: "new-google-contractor-sub",
            nonce: receipt.Nonce,
            email: "new.contractor@lankabuild.lk",
            issuedAt: now.AddSeconds(-5),
            expires: now.AddMinutes(10));

        var response = await client.PostAsJsonAsync("/v1/auth/google/exchange", new GoogleExchangeRequest(
            AttemptId: receipt.AttemptId,
            State: receipt.State,
            ClientPlatform: "AngularContractor",
            Proof: new GoogleProofDto(IdToken: token)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<GoogleExchangeResult>();
        Assert.NotNull(result);
        Assert.Equal("OnboardingRequired", result.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(result.OnboardingTicket));
        Assert.Equal("new.contractor@lankabuild.lk", result.Email);
    }

    private sealed class TestGoogleIdentityDirectory : IGoogleIdentityDirectory
    {
        public readonly Dictionary<(string Issuer, string Subject), LinkedGoogleAccount> LinkedAccounts = new();

        public LinkedGoogleAccount? FindByIssuerAndSubject(string issuer, string subject)
        {
            return LinkedAccounts.TryGetValue((issuer, subject), out var account) ? account : null;
        }

        public bool EmailIsUsedByUnlinkedAccount(string email, string issuer, string subject)
        {
            return false;
        }
    }
}
