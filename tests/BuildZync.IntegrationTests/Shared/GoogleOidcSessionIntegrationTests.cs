using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using BuildZync.Api;
using BuildZync.Api.Authentication;
using BuildZync.Api.Endpoints.Identity;
using BuildZync.Application.Identity.GoogleOidc;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Contracts.Modules.Identity;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BuildZync.IntegrationTests;

[Trait("Stakeholder", "Shared")]
public sealed class GoogleOidcSessionIntegrationTests : IDisposable
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";
    private const string TestGoogleIssuer = "https://accounts.google.com";
    private const string OwnerAudience = "flutter-owner-client-id.apps.googleusercontent.com";
    private const string ContractorAudience = "angular-contractor-client-id.apps.googleusercontent.com";
    private const string BuildZyncSessionIssuer = "https://auth.buildzync.test";

    private readonly RSA _googleRsa = RSA.Create(2048);
    private readonly RSA _sessionRsa = RSA.Create(3072);
    private readonly TestGoogleIdentityDirectory _directory = new();

    public void Dispose()
    {
        _googleRsa.Dispose();
        _sessionRsa.Dispose();
    }

    private sealed class TestHostSessionIssuanceGate(bool isApproved = true) : ISessionIssuanceGate
    {
        public bool IsIssuanceApproved => isApproved;
    }

    private sealed class StaticTestKeyProvider(RSA rsa) : IBuildZyncSigningKeyProvider
    {
        public BuildZyncSigningMaterial GetCurrentSigningMaterial() =>
            new("test-rsa-3072-key", new SigningCredentials(new RsaSecurityKey(rsa) { KeyId = "test-rsa-3072-key" }, SecurityAlgorithms.RsaSha256), rsa.KeySize);

        public IReadOnlyCollection<SecurityKey> GetValidationKeys() =>
            [new RsaSecurityKey(rsa) { KeyId = "test-rsa-3072-key" }];
    }

    private WebApplicationFactory<Program> CreateFactory(bool isIssuanceApproved = true, BuildZyncDbContext? externalDb = null)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnectionString);
            builder.UseSetting("BuildZync:GoogleOidc:Issuer", TestGoogleIssuer);
            builder.UseSetting("BuildZync:GoogleOidc:OwnerFlutterAudience", OwnerAudience);
            builder.UseSetting("BuildZync:GoogleOidc:ContractorAngularAudience", ContractorAudience);
            builder.UseSetting("BuildZync:GoogleOidc:UseInMemoryAttemptStore", "true");
            builder.UseSetting("BuildZync:Session:SameSite", "Lax");
            builder.UseSetting("BuildZync:Session:AllowedOrigins:0", "https://contractor.example.test");
            builder.UseEnvironment("Development");
            builder.ConfigureLogging(logging => logging.ClearProviders());

            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IGoogleIdTokenAuthenticator>();
                services.AddSingleton<IGoogleIdTokenAuthenticator>(
                    new IdentityModelGoogleIdTokenAuthenticator([TestGoogleIssuer], [_googleRsa]));

                services.RemoveAll<IGoogleIdentityDirectory>();
                services.AddSingleton<IGoogleIdentityDirectory>(_directory);

                if (externalDb is not null)
                {
                    services.RemoveAll<BuildZyncDbContext>();
                    services.AddSingleton(externalDb);
                }

                var issuanceGate = new TestHostSessionIssuanceGate(isIssuanceApproved);
                services.RemoveAll<ISessionIssuanceGate>();
                services.AddSingleton<ISessionIssuanceGate>(issuanceGate);

                var keyProvider = new StaticTestKeyProvider(_sessionRsa);
                services.RemoveAll<IBuildZyncSigningKeyProvider>();
                services.AddSingleton<IBuildZyncSigningKeyProvider>(keyProvider);

                services.AddBuildZyncJwtBearerAuthentication(BuildZyncSessionIssuer, keyProvider);
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    options.RequireHttpsMetadata = false;
                });
                services.PostConfigure<AuthenticationOptions>(options =>
                {
                    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
                });

                var tokenIssuer = new BuildZyncAccessTokenIssuer(BuildZyncSessionIssuer, keyProvider, issuanceGate);
                services.RemoveAll<BuildZyncAccessTokenIssuer>();
                services.AddSingleton(tokenIssuer);

                services.RemoveAll<ISessionFamilyWorkspace>();
                services.AddScoped<ISessionFamilyWorkspace, EfSessionFamilyWorkspace>();
                services.RemoveAll<IRefreshSessionWorkspace>();
                services.AddScoped<IRefreshSessionWorkspace, EfRefreshSessionWorkspace>();
                services.RemoveAll<ISessionManagementWorkspace>();
                services.AddScoped<ISessionManagementWorkspace, EfSessionManagementWorkspace>();
                services.RemoveAll<IActiveSessionStateResolver>();
                services.AddScoped<IActiveSessionStateResolver, EfActiveSessionStateResolver>();

                services.RemoveAll<ITrustedSessionCreationService>();
                services.AddScoped<ITrustedSessionCreationService>(sp =>
                    new EfTrustedSessionCreationService(
                        sp.GetRequiredService<ISessionFamilyWorkspace>(),
                        sp.GetRequiredService<BuildZyncDbContext>(),
                        tokenIssuer,
                        issuanceGate));
            });
        });
    }

    private static BuildZyncDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<BuildZyncDbContext>()
            .UseInMemoryDatabase("GoogleOidcSessionTest_" + Guid.NewGuid().ToString("N"))
            .Options;
        return new BuildZyncDbContext(options);
    }

    [Fact]
    public async Task CaseA_ExistingLinkedOwner_ReceivesMobileSessionWithRotatingRefreshAndBearerJwt()
    {
        await using var db = CreateInMemoryDbContext();
        var owner = new User
        {
            Id = "usr_owner_01",
            FullName = "Amara Silva",
            Email = "amara@example.com",
            Phone = "+94771000001",
            AccountCategory = AccountCategories.ProjectOwner,
            AccountState = AccountStates.Active,
            RegisteredAt = DateTimeOffset.UtcNow
        };
        db.Users.Add(owner);
        await db.SaveChangesAsync();

        _directory.LinkedAccounts[(TestGoogleIssuer, "google_sub_owner_01")] =
            new LinkedGoogleAccount(owner.Id, owner.Email, owner.AccountCategory, owner.AccountState, "Verified", owner.FullName);

        await using var factory = CreateFactory(isIssuanceApproved: true, externalDb: db);
        using var client = factory.CreateClient();

        // 1. Create Attempt for FlutterOwner
        var attemptResponse = await client.PostAsJsonAsync("/v1/auth/google/attempts",
            new GoogleAttemptRequest(GoogleClientPlatforms.FlutterOwner, GoogleWireCategories.Owner));
        Assert.Equal(HttpStatusCode.Created, attemptResponse.StatusCode);
        var receipt = await attemptResponse.Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        Assert.NotNull(receipt);

        // 2. Sign ID token
        var now = DateTimeOffset.UtcNow;
        var idToken = GoogleIdTokenFixtureSigner.CreateToken(
            _googleRsa,
            TestGoogleIssuer,
            OwnerAudience,
            "google_sub_owner_01",
            receipt.Nonce,
            owner.Email,
            now.AddSeconds(-5),
            now.AddMinutes(10));

        // 3. Exchange
        var exchangeResponse = await client.PostAsJsonAsync("/v1/auth/google/exchange",
            new GoogleExchangeRequest(receipt.AttemptId, receipt.State, GoogleClientPlatforms.FlutterOwner, new GoogleProofDto(IdToken: idToken)));
        Assert.Equal(HttpStatusCode.OK, exchangeResponse.StatusCode);

        var json = await exchangeResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Authenticated", json.GetProperty("outcome").GetString());
        var session = json.GetProperty("session");
        Assert.Equal(JsonValueKind.Object, session.ValueKind);

        var accessToken = session.GetProperty("accessToken").GetString();
        var refreshToken = session.GetProperty("refreshToken").GetString();
        var tokenType = session.GetProperty("tokenType").GetString();
        var userId = session.GetProperty("userId").GetString();
        var email = session.GetProperty("email").GetString();
        var userCategory = session.GetProperty("userCategory").GetString();

        Assert.False(string.IsNullOrWhiteSpace(accessToken));
        Assert.False(string.IsNullOrWhiteSpace(refreshToken));
        Assert.Equal("Bearer", tokenType);
        Assert.Equal(owner.Id, userId);
        Assert.Equal(owner.Email, email);
        Assert.Equal(GoogleWireCategories.Owner, userCategory);

        // 4. Validate JWT Claims and Signature
        var handler = new JsonWebTokenHandler();
        var validation = await handler.ValidateTokenAsync(accessToken, new TokenValidationParameters
        {
            ValidIssuer = BuildZyncSessionIssuer,
            ValidAudience = BuildZyncAccessTokenPolicy.Audience,
            IssuerSigningKey = new RsaSecurityKey(_sessionRsa) { KeyId = "test-rsa-3072-key" },
            ValidateLifetime = true
        });
        Assert.True(validation.IsValid);
        Assert.Equal(owner.Id, validation.ClaimsIdentity.FindFirst("sub")?.Value);
        Assert.False(string.IsNullOrWhiteSpace(validation.ClaimsIdentity.FindFirst("sid")?.Value));
    }

    [Fact]
    public async Task CaseB_ExistingLinkedContractor_ReceivesBrowserCookieTransport_AndNoRefreshTokenInJson()
    {
        await using var db = CreateInMemoryDbContext();
        var contractor = new User
        {
            Id = "usr_contractor_01",
            FullName = "Kamal Perera",
            Email = "kamal@builders.lk",
            Phone = "+94772000002",
            AccountCategory = AccountCategories.ContractorPm,
            AccountState = AccountStates.Active,
            OrganisationId = "org_buildzync_contractors",
            RegisteredAt = DateTimeOffset.UtcNow
        };
        db.Users.Add(contractor);
        await db.SaveChangesAsync();

        _directory.LinkedAccounts[(TestGoogleIssuer, "google_sub_contractor_01")] =
            new LinkedGoogleAccount(contractor.Id, contractor.Email, contractor.AccountCategory, contractor.AccountState, "Verified", contractor.FullName, contractor.OrganisationId);

        await using var factory = CreateFactory(isIssuanceApproved: true, externalDb: db);
        using var client = factory.CreateClient();

        // 1. Create Attempt for AngularContractor
        var attemptResponse = await client.PostAsJsonAsync("/v1/auth/google/attempts",
            new GoogleAttemptRequest(GoogleClientPlatforms.AngularContractor, GoogleWireCategories.ContractorPm));
        Assert.Equal(HttpStatusCode.Created, attemptResponse.StatusCode);
        var receipt = await attemptResponse.Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        Assert.NotNull(receipt);

        // 2. Sign ID token
        var now = DateTimeOffset.UtcNow;
        var idToken = GoogleIdTokenFixtureSigner.CreateToken(
            _googleRsa,
            TestGoogleIssuer,
            ContractorAudience,
            "google_sub_contractor_01",
            receipt.Nonce,
            contractor.Email,
            now.AddSeconds(-5),
            now.AddMinutes(10));

        // 3. Exchange with cross-origin Contractor browser Origin header
        using var exchangeRequest = new HttpRequestMessage(HttpMethod.Post, "/v1/auth/google/exchange")
        {
            Content = JsonContent.Create(new GoogleExchangeRequest(receipt.AttemptId, receipt.State, GoogleClientPlatforms.AngularContractor, new GoogleProofDto(IdToken: idToken)))
        };
        exchangeRequest.Headers.Add("Origin", "https://contractor.example.test");
        var exchangeResponse = await client.SendAsync(exchangeRequest);
        Assert.Equal(HttpStatusCode.OK, exchangeResponse.StatusCode);
        Assert.Equal("no-store", exchangeResponse.Headers.CacheControl?.ToString());
        Assert.Contains("https://contractor.example.test", exchangeResponse.Headers.GetValues("Access-Control-Allow-Origin"));
        Assert.Contains("true", exchangeResponse.Headers.GetValues("Access-Control-Allow-Credentials"));

        // Verify Set-Cookie headers contain HttpOnly refresh cookie and CSRF cookie
        var setCookies = exchangeResponse.Headers.GetValues("Set-Cookie").ToList();
        Assert.Contains(setCookies, c => c.Contains(SessionEndpoints.StandardRefreshCookie) && c.Contains("httponly", StringComparison.OrdinalIgnoreCase) && c.Contains("samesite=lax", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(setCookies, c => c.Contains(SessionEndpoints.CsrfCookieName));

        var json = await exchangeResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Authenticated", json.GetProperty("outcome").GetString());
        var session = json.GetProperty("session");

        var accessToken = session.GetProperty("accessToken").GetString();
        Assert.False(string.IsNullOrWhiteSpace(accessToken));

        // Security rule: browser transport must NOT return refresh token in readable JSON
        Assert.True(session.GetProperty("refreshToken").ValueKind is JsonValueKind.Null or JsonValueKind.Undefined);
        Assert.Equal(AccountCategories.ContractorPm, session.GetProperty("userCategory").GetString());
    }

    [Fact]
    public async Task CaseC_NewGoogleUser_ReturnsOnboardingRequired_WithBoundTicket_NoActiveSession()
    {
        await using var db = CreateInMemoryDbContext();
        await using var factory = CreateFactory(isIssuanceApproved: true, externalDb: db);
        using var client = factory.CreateClient();

        var attemptResponse = await client.PostAsJsonAsync("/v1/auth/google/attempts",
            new GoogleAttemptRequest(GoogleClientPlatforms.FlutterOwner, GoogleWireCategories.Owner));
        var receipt = await attemptResponse.Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        Assert.NotNull(receipt);

        var now = DateTimeOffset.UtcNow;
        var idToken = GoogleIdTokenFixtureSigner.CreateToken(
            _googleRsa,
            TestGoogleIssuer,
            OwnerAudience,
            "new_unlinked_google_subject_99",
            receipt.Nonce,
            "newowner@example.com",
            now.AddSeconds(-5),
            now.AddMinutes(10));

        var exchangeResponse = await client.PostAsJsonAsync("/v1/auth/google/exchange",
            new GoogleExchangeRequest(receipt.AttemptId, receipt.State, GoogleClientPlatforms.FlutterOwner, new GoogleProofDto(IdToken: idToken)));
        Assert.Equal(HttpStatusCode.OK, exchangeResponse.StatusCode);

        var result = await exchangeResponse.Content.ReadFromJsonAsync<GoogleExchangeResult>();
        Assert.NotNull(result);
        Assert.Equal("OnboardingRequired", result.Outcome);
        Assert.Null(result.Session);
        Assert.NotNull(result.OnboardingTicket);
        Assert.StartsWith("obt_", result.OnboardingTicket);
        Assert.True(result.ExpiresAt > DateTimeOffset.UtcNow);

        // Security check: no session family was created in database
        Assert.Empty(db.Set<AuthSession>());
    }

    [Fact]
    public async Task CaseD_IncompleteOnboarding_PendingUser_ReturnsOnboardingRequired_NoUnauthorizedSession()
    {
        await using var db = CreateInMemoryDbContext();
        var pendingUser = new User
        {
            Id = "usr_pending_01",
            FullName = "Pending Onboarding User",
            Email = "pending@example.com",
            Phone = "+94773000003",
            AccountCategory = AccountCategories.ProjectOwner,
            AccountState = AccountStates.Pending,
            RegisteredAt = DateTimeOffset.UtcNow
        };
        db.Users.Add(pendingUser);
        await db.SaveChangesAsync();

        _directory.LinkedAccounts[(TestGoogleIssuer, "google_sub_pending_01")] =
            new LinkedGoogleAccount(pendingUser.Id, pendingUser.Email, pendingUser.AccountCategory, pendingUser.AccountState, "None", pendingUser.FullName);

        await using var factory = CreateFactory(isIssuanceApproved: true, externalDb: db);
        using var client = factory.CreateClient();

        var attemptResponse = await client.PostAsJsonAsync("/v1/auth/google/attempts",
            new GoogleAttemptRequest(GoogleClientPlatforms.FlutterOwner, GoogleWireCategories.Owner));
        var receipt = await attemptResponse.Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        Assert.NotNull(receipt);

        var now = DateTimeOffset.UtcNow;
        var idToken = GoogleIdTokenFixtureSigner.CreateToken(
            _googleRsa,
            TestGoogleIssuer,
            OwnerAudience,
            "google_sub_pending_01",
            receipt.Nonce,
            pendingUser.Email,
            now.AddSeconds(-5),
            now.AddMinutes(10));

        var exchangeResponse = await client.PostAsJsonAsync("/v1/auth/google/exchange",
            new GoogleExchangeRequest(receipt.AttemptId, receipt.State, GoogleClientPlatforms.FlutterOwner, new GoogleProofDto(IdToken: idToken)));
        Assert.Equal(HttpStatusCode.OK, exchangeResponse.StatusCode);

        var result = await exchangeResponse.Content.ReadFromJsonAsync<GoogleExchangeResult>();
        Assert.NotNull(result);
        Assert.Equal("OnboardingRequired", result.Outcome);
        Assert.Null(result.Session);
        Assert.NotNull(result.OnboardingTicket);
        Assert.Empty(db.Set<AuthSession>());
    }

    [Fact]
    public async Task CaseE_SuspendedUser_Returns403Forbidden()
    {
        await using var db = CreateInMemoryDbContext();
        var suspendedUser = new User
        {
            Id = "usr_suspended_01",
            FullName = "Suspended User",
            Email = "suspended@example.com",
            Phone = "+94774000004",
            AccountCategory = AccountCategories.ProjectOwner,
            AccountState = AccountStates.Suspended,
            RegisteredAt = DateTimeOffset.UtcNow
        };
        db.Users.Add(suspendedUser);
        await db.SaveChangesAsync();

        _directory.LinkedAccounts[(TestGoogleIssuer, "google_sub_suspended_01")] =
            new LinkedGoogleAccount(suspendedUser.Id, suspendedUser.Email, suspendedUser.AccountCategory, suspendedUser.AccountState, "None", suspendedUser.FullName);

        await using var factory = CreateFactory(isIssuanceApproved: true, externalDb: db);
        using var client = factory.CreateClient();

        var attemptResponse = await client.PostAsJsonAsync("/v1/auth/google/attempts",
            new GoogleAttemptRequest(GoogleClientPlatforms.FlutterOwner, GoogleWireCategories.Owner));
        var receipt = await attemptResponse.Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        Assert.NotNull(receipt);

        var now = DateTimeOffset.UtcNow;
        var idToken = GoogleIdTokenFixtureSigner.CreateToken(
            _googleRsa,
            TestGoogleIssuer,
            OwnerAudience,
            "google_sub_suspended_01",
            receipt.Nonce,
            suspendedUser.Email,
            now.AddSeconds(-5),
            now.AddMinutes(10));

        var exchangeResponse = await client.PostAsJsonAsync("/v1/auth/google/exchange",
            new GoogleExchangeRequest(receipt.AttemptId, receipt.State, GoogleClientPlatforms.FlutterOwner, new GoogleProofDto(IdToken: idToken)));
        Assert.Equal(HttpStatusCode.Forbidden, exchangeResponse.StatusCode);
        Assert.Empty(db.Set<AuthSession>());
    }

    [Fact]
    public async Task CaseF_IdentityConflict_UnlinkedSubjectWithCollisionEmail_ReturnsAccountLinkRequired()
    {
        await using var db = CreateInMemoryDbContext();
        _directory.UnlinkedTakenEmails.Add("colliding_email@example.com");

        await using var factory = CreateFactory(isIssuanceApproved: true, externalDb: db);
        using var client = factory.CreateClient();

        var attemptResponse = await client.PostAsJsonAsync("/v1/auth/google/attempts",
            new GoogleAttemptRequest(GoogleClientPlatforms.FlutterOwner, GoogleWireCategories.Owner));
        var receipt = await attemptResponse.Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        Assert.NotNull(receipt);

        var now = DateTimeOffset.UtcNow;
        var idToken = GoogleIdTokenFixtureSigner.CreateToken(
            _googleRsa,
            TestGoogleIssuer,
            OwnerAudience,
            "unlinked_google_subject_with_collision",
            receipt.Nonce,
            "colliding_email@example.com",
            now.AddSeconds(-5),
            now.AddMinutes(10));

        var exchangeResponse = await client.PostAsJsonAsync("/v1/auth/google/exchange",
            new GoogleExchangeRequest(receipt.AttemptId, receipt.State, GoogleClientPlatforms.FlutterOwner, new GoogleProofDto(IdToken: idToken)));
        Assert.Equal(HttpStatusCode.OK, exchangeResponse.StatusCode);

        var result = await exchangeResponse.Content.ReadFromJsonAsync<GoogleExchangeResult>();
        Assert.NotNull(result);
        Assert.Equal("AccountLinkRequired", result.Outcome);
        Assert.Null(result.Session);
        Assert.Null(result.OnboardingTicket);
        Assert.Empty(db.Set<AuthSession>());
    }

    [Fact]
    public async Task AdminUser_GoogleLogin_Returns403Forbidden()
    {
        await using var db = CreateInMemoryDbContext();
        var admin = new User
        {
            Id = "usr_admin_01",
            FullName = "Platform Administrator",
            Email = "admin@buildzync.com",
            Phone = "+94775000005",
            AccountCategory = AccountCategories.PlatformAdmin,
            AccountState = AccountStates.Active,
            MfaEnabled = true,
            RegisteredAt = DateTimeOffset.UtcNow
        };
        db.Users.Add(admin);
        await db.SaveChangesAsync();

        _directory.LinkedAccounts[(TestGoogleIssuer, "google_sub_admin_01")] =
            new LinkedGoogleAccount(admin.Id, admin.Email, admin.AccountCategory, admin.AccountState, "Verified", admin.FullName);

        await using var factory = CreateFactory(isIssuanceApproved: true, externalDb: db);
        using var client = factory.CreateClient();

        var attemptResponse = await client.PostAsJsonAsync("/v1/auth/google/attempts",
            new GoogleAttemptRequest(GoogleClientPlatforms.FlutterOwner, GoogleWireCategories.Owner));
        var receipt = await attemptResponse.Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        Assert.NotNull(receipt);

        var now = DateTimeOffset.UtcNow;
        var idToken = GoogleIdTokenFixtureSigner.CreateToken(
            _googleRsa,
            TestGoogleIssuer,
            OwnerAudience,
            "google_sub_admin_01",
            receipt.Nonce,
            admin.Email,
            now.AddSeconds(-5),
            now.AddMinutes(10));

        var exchangeResponse = await client.PostAsJsonAsync("/v1/auth/google/exchange",
            new GoogleExchangeRequest(receipt.AttemptId, receipt.State, GoogleClientPlatforms.FlutterOwner, new GoogleProofDto(IdToken: idToken)));
        Assert.Equal(HttpStatusCode.Forbidden, exchangeResponse.StatusCode);
        Assert.Empty(db.Set<AuthSession>());
    }

    [Fact]
    public async Task ClosedIssuanceGate_FailsClosedWith503ServiceUnavailable_NoOrphanSessionFamily()
    {
        await using var db = CreateInMemoryDbContext();
        var owner = new User
        {
            Id = "usr_owner_02",
            FullName = "Sunil Silva",
            Email = "sunil@example.com",
            Phone = "+94776000006",
            AccountCategory = AccountCategories.ProjectOwner,
            AccountState = AccountStates.Active,
            RegisteredAt = DateTimeOffset.UtcNow
        };
        db.Users.Add(owner);
        await db.SaveChangesAsync();

        _directory.LinkedAccounts[(TestGoogleIssuer, "google_sub_owner_02")] =
            new LinkedGoogleAccount(owner.Id, owner.Email, owner.AccountCategory, owner.AccountState, "Verified", owner.FullName);

        // Security check: issuance gate is CLOSED
        await using var factory = CreateFactory(isIssuanceApproved: false, externalDb: db);
        using var client = factory.CreateClient();

        var attemptResponse = await client.PostAsJsonAsync("/v1/auth/google/attempts",
            new GoogleAttemptRequest(GoogleClientPlatforms.FlutterOwner, GoogleWireCategories.Owner));
        var receipt = await attemptResponse.Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        Assert.NotNull(receipt);

        var now = DateTimeOffset.UtcNow;
        var idToken = GoogleIdTokenFixtureSigner.CreateToken(
            _googleRsa,
            TestGoogleIssuer,
            OwnerAudience,
            "google_sub_owner_02",
            receipt.Nonce,
            owner.Email,
            now.AddSeconds(-5),
            now.AddMinutes(10));

        var exchangeResponse = await client.PostAsJsonAsync("/v1/auth/google/exchange",
            new GoogleExchangeRequest(receipt.AttemptId, receipt.State, GoogleClientPlatforms.FlutterOwner, new GoogleProofDto(IdToken: idToken)));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, exchangeResponse.StatusCode);

        // Fail-closed invariant: NO orphan session family created in database
        Assert.Empty(db.Set<AuthSession>());
    }

    [Fact]
    public async Task ActiveFamilyLimitReached_Returns403Forbidden()
    {
        await using var db = CreateInMemoryDbContext();
        var owner = new User
        {
            Id = "usr_owner_limit",
            FullName = "Limited User",
            Email = "limited@example.com",
            Phone = "+94777000007",
            AccountCategory = AccountCategories.ProjectOwner,
            AccountState = AccountStates.Active,
            RegisteredAt = DateTimeOffset.UtcNow
        };
        db.Users.Add(owner);

        // Pre-seed maximum active families for ProjectOwner (limit is 5)
        var now = DateTimeOffset.UtcNow;
        for (int i = 0; i < 5; i++)
        {
            db.Set<AuthSession>().Add(new AuthSession
            {
                Id = "ses_existing_" + i,
                UserId = owner.Id,
                FamilyId = "fam_existing_" + i,
                RefreshTokenHash = "dummy_hash_" + i,
                CreatedAt = now.AddHours(-1),
                ExpiresAt = now.AddHours(1),
                FamilyExpiresAt = now.AddDays(7)
            });
        }
        await db.SaveChangesAsync();

        _directory.LinkedAccounts[(TestGoogleIssuer, "google_sub_owner_limit")] =
            new LinkedGoogleAccount(owner.Id, owner.Email, owner.AccountCategory, owner.AccountState, "Verified", owner.FullName);

        await using var factory = CreateFactory(isIssuanceApproved: true, externalDb: db);
        using var client = factory.CreateClient();

        var attemptResponse = await client.PostAsJsonAsync("/v1/auth/google/attempts",
            new GoogleAttemptRequest(GoogleClientPlatforms.FlutterOwner, GoogleWireCategories.Owner));
        var receipt = await attemptResponse.Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        Assert.NotNull(receipt);

        var idToken = GoogleIdTokenFixtureSigner.CreateToken(
            _googleRsa,
            TestGoogleIssuer,
            OwnerAudience,
            "google_sub_owner_limit",
            receipt.Nonce,
            owner.Email,
            now.AddSeconds(-5),
            now.AddMinutes(10));

        var exchangeResponse = await client.PostAsJsonAsync("/v1/auth/google/exchange",
            new GoogleExchangeRequest(receipt.AttemptId, receipt.State, GoogleClientPlatforms.FlutterOwner, new GoogleProofDto(IdToken: idToken)));
        Assert.Equal(HttpStatusCode.Forbidden, exchangeResponse.StatusCode);

        // Invariant: still exactly 5 sessions, no sixth family admitted
        Assert.Equal(5, db.Set<AuthSession>().Count());
    }

    [Fact]
    public async Task FullLifecycle_Exchange_ThenRefreshRotation_ThenSignOut()
    {
        await using var db = CreateInMemoryDbContext();
        var owner = new User
        {
            Id = "usr_owner_lifecycle",
            FullName = "Lifecycle Owner",
            Email = "lifecycle@example.com",
            Phone = "+94778000008",
            AccountCategory = AccountCategories.ProjectOwner,
            AccountState = AccountStates.Active,
            RegisteredAt = DateTimeOffset.UtcNow
        };
        db.Users.Add(owner);
        await db.SaveChangesAsync();

        _directory.LinkedAccounts[(TestGoogleIssuer, "google_sub_owner_lifecycle")] =
            new LinkedGoogleAccount(owner.Id, owner.Email, owner.AccountCategory, owner.AccountState, "Verified", owner.FullName);

        await using var factory = CreateFactory(isIssuanceApproved: true, externalDb: db);
        using var client = factory.CreateClient();

        // 1. Google Exchange
        var attemptResponse = await client.PostAsJsonAsync("/v1/auth/google/attempts",
            new GoogleAttemptRequest(GoogleClientPlatforms.FlutterOwner, GoogleWireCategories.Owner));
        var receipt = await attemptResponse.Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        Assert.NotNull(receipt);

        var now = DateTimeOffset.UtcNow;
        var idToken = GoogleIdTokenFixtureSigner.CreateToken(
            _googleRsa,
            TestGoogleIssuer,
            OwnerAudience,
            "google_sub_owner_lifecycle",
            receipt.Nonce,
            owner.Email,
            now.AddSeconds(-5),
            now.AddMinutes(10));

        var exchangeResponse = await client.PostAsJsonAsync("/v1/auth/google/exchange",
            new GoogleExchangeRequest(receipt.AttemptId, receipt.State, GoogleClientPlatforms.FlutterOwner, new GoogleProofDto(IdToken: idToken)));
        Assert.Equal(HttpStatusCode.OK, exchangeResponse.StatusCode);

        var exchangeJson = await exchangeResponse.Content.ReadFromJsonAsync<JsonElement>();
        var session = exchangeJson.GetProperty("session");
        var initialAccessToken = session.GetProperty("accessToken").GetString()!;
        var initialRefreshToken = session.GetProperty("refreshToken").GetString()!;

        // 2. Call GET /v1/me/sessions with access token
        using var meRequest = new HttpRequestMessage(HttpMethod.Get, "/v1/me/sessions");
        meRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", initialAccessToken);
        var meResponse = await client.SendAsync(meRequest);
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);
        var sessionList = await meResponse.Content.ReadFromJsonAsync<SessionListResponse>();
        Assert.NotNull(sessionList);
        Assert.Single(sessionList.Sessions);
        Assert.True(sessionList.Sessions[0].IsCurrent);

        // 3. Rotate session via POST /v1/auth/session/refresh
        var refreshResponse = await client.PostAsJsonAsync("/v1/auth/session/refresh",
            new RefreshSessionRequest(initialRefreshToken));
        Assert.Equal(HttpStatusCode.OK, refreshResponse.StatusCode);
        var rotatedSession = await refreshResponse.Content.ReadFromJsonAsync<MobileRefreshSessionResponse>();
        Assert.NotNull(rotatedSession);
        Assert.NotEqual(initialAccessToken, rotatedSession.AccessToken);
        Assert.NotEqual(initialRefreshToken, rotatedSession.RefreshToken);

        // 4. Sign out with rotated access token
        using var signOutRequest = new HttpRequestMessage(HttpMethod.Post, "/v1/auth/sign-out");
        signOutRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", rotatedSession.AccessToken);
        var signOutResponse = await client.SendAsync(signOutRequest);
        Assert.Equal(HttpStatusCode.OK, signOutResponse.StatusCode);

        // 5. Refreshing signed-out session fails
        var postSignOutRefreshResponse = await client.PostAsJsonAsync("/v1/auth/session/refresh",
            new RefreshSessionRequest(rotatedSession.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, postSignOutRefreshResponse.StatusCode);

        // 6. Old refresh token cannot be reused
        var reuseResponse = await client.PostAsJsonAsync("/v1/auth/session/refresh",
            new RefreshSessionRequest(initialRefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, reuseResponse.StatusCode);
    }

    [Fact]
    public async Task ReplayedAttempt_IsRejectedWith400BadRequest()
    {
        await using var db = CreateInMemoryDbContext();
        var owner = new User
        {
            Id = "usr_replay_check",
            FullName = "Replay Check",
            Email = "replay@example.com",
            Phone = "+94779000009",
            AccountCategory = AccountCategories.ProjectOwner,
            AccountState = AccountStates.Active,
            RegisteredAt = DateTimeOffset.UtcNow
        };
        db.Users.Add(owner);
        await db.SaveChangesAsync();

        _directory.LinkedAccounts[(TestGoogleIssuer, "google_sub_replay_check")] =
            new LinkedGoogleAccount(owner.Id, owner.Email, owner.AccountCategory, owner.AccountState, "Verified", owner.FullName);

        await using var factory = CreateFactory(isIssuanceApproved: true, externalDb: db);
        using var client = factory.CreateClient();

        var attemptResponse = await client.PostAsJsonAsync("/v1/auth/google/attempts",
            new GoogleAttemptRequest(GoogleClientPlatforms.FlutterOwner, GoogleWireCategories.Owner));
        var receipt = await attemptResponse.Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        Assert.NotNull(receipt);

        var now = DateTimeOffset.UtcNow;
        var idToken = GoogleIdTokenFixtureSigner.CreateToken(
            _googleRsa,
            TestGoogleIssuer,
            OwnerAudience,
            "google_sub_replay_check",
            receipt.Nonce,
            owner.Email,
            now.AddSeconds(-5),
            now.AddMinutes(10));

        var req = new GoogleExchangeRequest(receipt.AttemptId, receipt.State, GoogleClientPlatforms.FlutterOwner, new GoogleProofDto(IdToken: idToken));

        var first = await client.PostAsJsonAsync("/v1/auth/google/exchange", req);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        // Second exchange on consumed attempt fails
        var second = await client.PostAsJsonAsync("/v1/auth/google/exchange", req);
        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
    }

    [Fact]
    public async Task ForgedOrMismatchedState_IsRejectedWith400BadRequest()
    {
        await using var db = CreateInMemoryDbContext();
        await using var factory = CreateFactory(isIssuanceApproved: true, externalDb: db);
        using var client = factory.CreateClient();

        var attemptResponse = await client.PostAsJsonAsync("/v1/auth/google/attempts",
            new GoogleAttemptRequest(GoogleClientPlatforms.FlutterOwner, GoogleWireCategories.Owner));
        var receipt = await attemptResponse.Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        Assert.NotNull(receipt);

        var now = DateTimeOffset.UtcNow;
        var idToken = GoogleIdTokenFixtureSigner.CreateToken(
            _googleRsa,
            TestGoogleIssuer,
            OwnerAudience,
            "google_sub_any",
            receipt.Nonce,
            "any@example.com",
            now.AddSeconds(-5),
            now.AddMinutes(10));

        var req = new GoogleExchangeRequest(receipt.AttemptId, "wrong_tampered_state", GoogleClientPlatforms.FlutterOwner, new GoogleProofDto(IdToken: idToken));
        var response = await client.PostAsJsonAsync("/v1/auth/google/exchange", req);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task EfGoogleIdentityDirectory_MatchesEmailCaseInsensitively()
    {
        await using var db = CreateInMemoryDbContext();
        db.Users.Add(new User
        {
            Id = "usr_case_email",
            FullName = "Case Email User",
            Email = "alice.unlinked@buildzync.lk",
            Phone = "+94770001122",
            AccountCategory = AccountCategories.ProjectOwner,
            AccountState = AccountStates.Active,
            RegisteredAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var directory = new EfGoogleIdentityDirectory(db);
        Assert.True(directory.EmailIsUsedByUnlinkedAccount(
            "AlIcE.Unlinked@BuildZync.LK",
            TestGoogleIssuer,
            "some-other-google-sub"));
    }

    private sealed class TestGoogleIdentityDirectory : IGoogleIdentityDirectory
    {
        public readonly Dictionary<(string Issuer, string Subject), LinkedGoogleAccount> LinkedAccounts = new();
        public readonly HashSet<string> UnlinkedTakenEmails = new(StringComparer.OrdinalIgnoreCase);

        public LinkedGoogleAccount? FindByIssuerAndSubject(string issuer, string subject)
        {
            return LinkedAccounts.TryGetValue((issuer, subject), out var account) ? account : null;
        }

        public bool EmailIsUsedByUnlinkedAccount(string email, string issuer, string subject)
        {
            return UnlinkedTakenEmails.Contains(email);
        }
    }
}
