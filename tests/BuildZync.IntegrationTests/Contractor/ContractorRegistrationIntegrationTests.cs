using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using BuildZync.Api;
using BuildZync.Api.Authentication;
using BuildZync.Api.Endpoints.Identity;
using BuildZync.Application.Identity.GoogleOidc;
using BuildZync.Application.Identity.Onboarding;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Contracts.Modules.Identity;
using BuildZync.Domain.Modules.AdminGovernance;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BuildZync.IntegrationTests;

[Trait("Stakeholder", "Contractor")]
[Trait("Stakeholder", "Owner")]
[Trait("Stakeholder", "SiteSupervisor")]
[Trait("Stakeholder", "Admin")]
[Trait("Stakeholder", "Shared")]
public sealed class ContractorRegistrationIntegrationTests
{
    private const string Issuer = "https://auth.buildzync.test";
    private const string KeyId = "test-rsa-3072-contractor-reg-v1";
    private const string AllowedOrigin = "http://localhost:4200";
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private sealed class TestSessionIssuanceGate(bool approved) : ISessionIssuanceGate
    {
        public bool IsIssuanceApproved => approved;
    }

    private sealed class StaticTestKeyProvider(RSA rsa) : IBuildZyncSigningKeyProvider
    {
        public BuildZyncSigningMaterial GetCurrentSigningMaterial()
        {
            var key = new RsaSecurityKey(rsa) { KeyId = KeyId };
            return new BuildZyncSigningMaterial(
                KeyId,
                new SigningCredentials(key, SecurityAlgorithms.RsaSha256),
                rsa.KeySize);
        }

        public IReadOnlyCollection<SecurityKey> GetValidationKeys() =>
            [new RsaSecurityKey(rsa) { KeyId = KeyId }];
    }

    private sealed class CapturingOtpSink : IOtpNotificationSink
    {
        public string? LastEmail { get; private set; }
        public string? LastCode { get; private set; }
        public string? LastInvitedEmail { get; private set; }
        public string? LastActivationUrl { get; private set; }
        public List<(string Email, string Code)> Deliveries { get; } = [];

        public Task DeliverRegistrationOtpAsync(
            string email,
            string fullName,
            string code,
            DateTimeOffset expiresAt,
            CancellationToken cancellationToken = default)
        {
            LastEmail = email;
            LastCode = code;
            Deliveries.Add((email, code));
            return Task.CompletedTask;
        }

        public Task DeliverStaffInvitationAsync(
            string email,
            string fullName,
            string organisationName,
            string role,
            string activationUrl,
            DateTimeOffset expiresAt,
            CancellationToken cancellationToken = default)
        {
            LastInvitedEmail = email;
            LastActivationUrl = activationUrl;
            return Task.CompletedTask;
        }
    }

    private static WebApplicationFactory<Program> CreateFactory(
        string dbName,
        CapturingOtpSink otpSink,
        bool approveSessionIssuance,
        RSA? rsa = null)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnectionString);
            builder.UseSetting("BuildZync:Session:AllowedOrigins:0", AllowedOrigin);
            builder.UseEnvironment("Development");
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<DbContextOptions<BuildZyncDbContext>>();
                services.RemoveAll<BuildZyncDbContext>();
                services.AddScoped(_ => new BuildZyncDbContext(
                    new DbContextOptionsBuilder<BuildZyncDbContext>()
                        .UseInMemoryDatabase(dbName)
                        .Options));

                services.RemoveAll<IOtpNotificationSink>();
                services.AddSingleton<IOtpNotificationSink>(otpSink);

                services.RemoveAll<ISessionIssuanceGate>();
                var gate = new TestSessionIssuanceGate(approveSessionIssuance);
                services.AddSingleton<ISessionIssuanceGate>(gate);

                services.RemoveAll<BuildZyncAccessTokenIssuer>();
                if (approveSessionIssuance && rsa is not null)
                {
                    var keyProvider = new StaticTestKeyProvider(rsa);
                    services.RemoveAll<IBuildZyncSigningKeyProvider>();
                    services.AddSingleton<IBuildZyncSigningKeyProvider>(keyProvider);
                    services.AddBuildZyncJwtBearerAuthentication(Issuer, keyProvider);
                    services.AddSingleton(new BuildZyncAccessTokenIssuer(Issuer, keyProvider, gate));
                }
            });
        });
    }

    private static ContractorRegisterRequest ValidRegisterRequest(
        string email = "chamara@lankabuild.lk",
        string brn = "PV-99881") =>
        new(
            FullName: "Eng. Chamara Fernando",
            Email: email,
            Phone: "+94 77 111 2222",
            LegalName: "Lanka Precision Builders (Pvt) Ltd",
            District: "Colombo",
            Password: "StrongPassword123",
            TradingName: "Lanka Precision",
            BusinessRegNo: brn,
            CidaGrade: "C2",
            HeadOfficeAddress: "42 Galle Road, Colombo 03");

    [Fact]
    public async Task RegisterContractor_PersistsPendingUserOrganisationMembershipAndHashedOtp_AndSendsOtp()
    {
        var otpSink = new CapturingOtpSink();
        var dbName = "ContractorReg_Persist_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName, otpSink, approveSessionIssuance: false);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/v1/auth/contractor/register", ValidRegisterRequest());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());

        var body = await response.Content.ReadFromJsonAsync<ContractorRegisterResponse>();
        Assert.NotNull(body);
        Assert.True(body.Ok);
        Assert.True(body.RequiresOtp);
        Assert.True(body.VerificationRequired);
        Assert.Equal("chamara@lankabuild.lk", body.Email);
        Assert.False(string.IsNullOrWhiteSpace(body.UserId));
        Assert.False(string.IsNullOrWhiteSpace(body.OrganisationId));

        Assert.Equal("chamara@lankabuild.lk", otpSink.LastEmail);
        Assert.NotNull(otpSink.LastCode);
        Assert.Equal(6, otpSink.LastCode!.Length);
        Assert.All(otpSink.LastCode, c => Assert.True(char.IsDigit(c)));

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();

        var user = await db.Users.SingleAsync(u => u.Id == body.UserId);
        Assert.Equal(AccountStates.Pending, user.AccountState);
        Assert.Equal(AccountCategories.ContractorPm, user.AccountCategory);
        Assert.False(string.IsNullOrWhiteSpace(user.PasswordHash));
        Assert.DoesNotContain("StrongPassword123", user.PasswordHash, StringComparison.Ordinal);

        var org = await db.Organisations.SingleAsync(o => o.Id == body.OrganisationId);
        Assert.Equal("PendingReview", org.VerificationState);
        Assert.Equal("PV-99881", org.BusinessRegNo);
        Assert.Equal("C2", org.CidaGrade);
        Assert.Equal(user.Id, org.OwnerPmUserId);

        var membership = await db.Set<OrganisationMembership>().SingleAsync(m => m.UserId == user.Id && m.OrgId == org.Id);
        Assert.Equal(OnboardingMembershipAssignment.RegisteringMemberRole, membership.MembershipRole);
        Assert.Equal(OnboardingMembershipAssignment.AssignedStatus, membership.Status);

        var challenge = await db.Set<AuthChallenge>().SingleAsync(c => c.UserId == user.Id);
        Assert.Equal(ContractorRegistrationService.RegistrationOtpPurpose, challenge.Purpose);
        Assert.NotEqual(otpSink.LastCode, challenge.SecretHash);
        Assert.Equal(SecretDigest.Sha256Hex(otpSink.LastCode), challenge.SecretHash);
        Assert.Null(challenge.ConsumedAt);
    }

    [Fact]
    public async Task RegisterContractor_DuplicateEmailOrBrn_Returns409Conflict()
    {
        var otpSink = new CapturingOtpSink();
        var dbName = "ContractorReg_Dup_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName, otpSink, approveSessionIssuance: false);
        using var client = factory.CreateClient();

        using var first = await client.PostAsJsonAsync("/v1/auth/contractor/register", ValidRegisterRequest());
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        using var dupEmail = await client.PostAsJsonAsync("/v1/auth/contractor/register", ValidRegisterRequest(brn: "PV-99882"));
        Assert.Equal(HttpStatusCode.Conflict, dupEmail.StatusCode);

        using var dupBrn = await client.PostAsJsonAsync("/v1/auth/contractor/register", ValidRegisterRequest(email: "other@lankabuild.lk"));
        Assert.Equal(HttpStatusCode.Conflict, dupBrn.StatusCode);
    }

    [Fact]
    public async Task RegisterContractor_InvalidInputOrShortPassword_Returns400BadRequest()
    {
        var otpSink = new CapturingOtpSink();
        var dbName = "ContractorReg_Invalid_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName, otpSink, approveSessionIssuance: false);
        using var client = factory.CreateClient();

        var shortPassword = ValidRegisterRequest() with { Password = "short" };
        using var shortResp = await client.PostAsJsonAsync("/v1/auth/contractor/register", shortPassword);
        Assert.Equal(HttpStatusCode.BadRequest, shortResp.StatusCode);

        var missingLegal = ValidRegisterRequest() with { LegalName = "  " };
        using var legalResp = await client.PostAsJsonAsync("/v1/auth/contractor/register", missingLegal);
        Assert.Equal(HttpStatusCode.BadRequest, legalResp.StatusCode);

        var optionalFieldsOmitted = ValidRegisterRequest() with { BusinessRegNo = "  ", HeadOfficeAddress = null };
        using var optionalResp = await client.PostAsJsonAsync("/v1/auth/contractor/register", optionalFieldsOmitted);
        Assert.Equal(HttpStatusCode.Created, optionalResp.StatusCode);
    }

    [Fact]
    public async Task VerifyOtp_WrongCodeIncrementsAttemptsAndLocksAtFive()
    {
        var otpSink = new CapturingOtpSink();
        var dbName = "ContractorReg_OtpLock_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName, otpSink, approveSessionIssuance: false);
        using var client = factory.CreateClient();

        using var regResp = await client.PostAsJsonAsync("/v1/auth/contractor/register", ValidRegisterRequest());
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);

        var wrongCode = otpSink.LastCode == "000000" ? "111111" : "000000";

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            using var badResp = await client.PostAsJsonAsync(
                "/v1/auth/mfa/verify",
                new ContractorVerifyOtpRequest("chamara@lankabuild.lk", wrongCode));
            Assert.Equal(HttpStatusCode.Unauthorized, badResp.StatusCode);
        }

        using var fifthResp = await client.PostAsJsonAsync(
            "/v1/auth/mfa/verify",
            new ContractorVerifyOtpRequest("chamara@lankabuild.lk", wrongCode));
        Assert.Equal(HttpStatusCode.TooManyRequests, fifthResp.StatusCode);

        // Even the originally correct code must now be rejected once attempt limit reached
        using var blockedResp = await client.PostAsJsonAsync(
            "/v1/auth/mfa/verify",
            new ContractorVerifyOtpRequest("chamara@lankabuild.lk", otpSink.LastCode!));
        Assert.Equal(HttpStatusCode.TooManyRequests, blockedResp.StatusCode);
    }

    [Fact]
    public async Task ResendOtp_InvalidatesOldCodeAndAllowsFreshCode()
    {
        var otpSink = new CapturingOtpSink();
        var dbName = "ContractorReg_Resend_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName, otpSink, approveSessionIssuance: false);
        using var client = factory.CreateClient();

        using var regResp = await client.PostAsJsonAsync("/v1/auth/contractor/register", ValidRegisterRequest());
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);
        var firstCode = otpSink.LastCode!;

        using var resendResp = await client.PostAsJsonAsync(
            "/v1/auth/contractor/resend-otp",
            new ContractorResendOtpRequest("chamara@lankabuild.lk"));
        Assert.Equal(HttpStatusCode.OK, resendResp.StatusCode);
        Assert.Equal(2, otpSink.Deliveries.Count);
        var secondCode = otpSink.LastCode!;

        if (!string.Equals(firstCode, secondCode, StringComparison.Ordinal))
        {
            using var oldAttempt = await client.PostAsJsonAsync(
                "/v1/auth/mfa/verify",
                new ContractorVerifyOtpRequest("chamara@lankabuild.lk", firstCode));
            Assert.Equal(HttpStatusCode.Unauthorized, oldAttempt.StatusCode);
        }

        using var freshAttempt = await client.PostAsJsonAsync(
            "/v1/auth/mfa/verify",
            new ContractorVerifyOtpRequest("chamara@lankabuild.lk", secondCode));
        Assert.Equal(HttpStatusCode.OK, freshAttempt.StatusCode);
        var body = await freshAttempt.Content.ReadFromJsonAsync<ContractorSignInResponse>();
        Assert.NotNull(body);
        Assert.True(body.Ok);
        Assert.True(body.Activated);
    }

    [Fact]
    public async Task VerifyOtp_WhenIssuanceGateApproved_ActivatesUserAndIssuesCookiesAndJwt()
    {
        using var rsa = RSA.Create(3072);
        var otpSink = new CapturingOtpSink();
        var dbName = "ContractorReg_ApprovedOtp_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName, otpSink, approveSessionIssuance: true, rsa);
        using var client = factory.CreateClient();

        using var regResp = await client.PostAsJsonAsync("/v1/auth/contractor/register", ValidRegisterRequest());
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);

        using var verifyResp = await client.PostAsJsonAsync(
            "/v1/auth/mfa/verify",
            new ContractorVerifyOtpRequest("chamara@lankabuild.lk", otpSink.LastCode!));
        Assert.Equal(HttpStatusCode.OK, verifyResp.StatusCode);
        Assert.Equal("no-store", verifyResp.Headers.CacheControl?.ToString());

        Assert.True(verifyResp.Headers.TryGetValues("Set-Cookie", out var cookieHeaders));
        var cookies = cookieHeaders.ToList();
        Assert.Contains(cookies, c => c.StartsWith($"{SessionEndpoints.StandardRefreshCookie}=", StringComparison.Ordinal));
        Assert.Contains(cookies, c => c.StartsWith($"{SessionEndpoints.CsrfCookieName}=", StringComparison.Ordinal));

        var body = await verifyResp.Content.ReadFromJsonAsync<ContractorSignInResponse>();
        Assert.NotNull(body);
        Assert.True(body.Ok);
        Assert.True(body.Activated);
        Assert.Equal("/contractor/dashboard", body.RedirectTo);
        Assert.NotNull(body.Session);
        Assert.Equal(string.Empty, body.Session.RefreshToken);
        Assert.False(string.IsNullOrWhiteSpace(body.Session.AccessToken));

        var keyProvider = new StaticTestKeyProvider(rsa);
        var validationParams = BuildZyncJwtValidation.CreateParameters(Issuer, keyProvider.GetValidationKeys());
        var tokenHandler = new JsonWebTokenHandler();
        var validation = await tokenHandler.ValidateTokenAsync(body.Session.AccessToken, validationParams);
        Assert.True(validation.IsValid, validation.Exception?.Message);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
        var user = await db.Users.SingleAsync(u => u.Email == "chamara@lankabuild.lk");
        Assert.Equal("Active", user.AccountState);
    }

    [Fact]
    public async Task VerifyOtp_WhenProductionGateClosed_ActivatesUserButIssuesNoSessionOrCookies()
    {
        var otpSink = new CapturingOtpSink();
        var dbName = "ContractorReg_ClosedGateOtp_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName, otpSink, approveSessionIssuance: false);
        using var client = factory.CreateClient();

        using var regResp = await client.PostAsJsonAsync("/v1/auth/contractor/register", ValidRegisterRequest());
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);

        using var verifyResp = await client.PostAsJsonAsync(
            "/v1/auth/mfa/verify",
            new ContractorVerifyOtpRequest("chamara@lankabuild.lk", otpSink.LastCode!));
        Assert.Equal(HttpStatusCode.OK, verifyResp.StatusCode);
        Assert.False(verifyResp.Headers.Contains("Set-Cookie"));

        var body = await verifyResp.Content.ReadFromJsonAsync<ContractorSignInResponse>();
        Assert.NotNull(body);
        Assert.True(body.Ok);
        Assert.True(body.Activated);
        Assert.Null(body.Session);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
        var user = await db.Users.SingleAsync(u => u.Email == "chamara@lankabuild.lk");
        Assert.Equal("Active", user.AccountState);
        Assert.Empty(await db.Set<AuthSession>().ToListAsync());
    }

    [Fact]
    public async Task SignIn_VerifiedContractorWithCorrectPassword_IssuesSession_AndRejectsWrongPasswordOrPending()
    {
        using var rsa = RSA.Create(3072);
        var otpSink = new CapturingOtpSink();
        var dbName = "ContractorReg_SignIn_" + Guid.NewGuid().ToString("N");

        await using (var closedFactory = CreateFactory(dbName, otpSink, approveSessionIssuance: false))
        {
            using var closedClient = closedFactory.CreateClient();
            using var regResp = await closedClient.PostAsJsonAsync("/v1/auth/contractor/register", ValidRegisterRequest());
            Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);

            // Pending account trying to sign in gets RequiresOtp = true
            using var pendingSignIn = await closedClient.PostAsJsonAsync(
                "/v1/auth/sign-in",
                new ContractorSignInRequest("chamara@lankabuild.lk", "StrongPassword123"));
            Assert.Equal(HttpStatusCode.OK, pendingSignIn.StatusCode);
            var pendingBody = await pendingSignIn.Content.ReadFromJsonAsync<ContractorSignInResponse>();
            Assert.NotNull(pendingBody);
            Assert.False(pendingBody.Ok);
            Assert.True(pendingBody.RequiresOtp);

            // Verify OTP under closed gate to activate user
            using var verifyResp = await closedClient.PostAsJsonAsync(
                "/v1/auth/mfa/verify",
                new ContractorVerifyOtpRequest("chamara@lankabuild.lk", otpSink.LastCode!));
            Assert.Equal(HttpStatusCode.OK, verifyResp.StatusCode);

            // Closed gate blocks session issuance on /v1/auth/sign-in with 503
            using var closedSignIn = await closedClient.PostAsJsonAsync(
                "/v1/auth/sign-in",
                new ContractorSignInRequest("chamara@lankabuild.lk", "StrongPassword123"));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, closedSignIn.StatusCode);
        }

        // Now with gate approved on same InMemory DB name
        await using var approvedFactory = CreateFactory(dbName, otpSink, approveSessionIssuance: true, rsa);
        using var approvedClient = approvedFactory.CreateClient();

        using var wrongPw = await approvedClient.PostAsJsonAsync(
            "/v1/auth/sign-in",
            new ContractorSignInRequest("chamara@lankabuild.lk", "WrongPassword123"));
        Assert.Equal(HttpStatusCode.Unauthorized, wrongPw.StatusCode);

        using var okSignIn = await approvedClient.PostAsJsonAsync(
            "/v1/auth/sign-in",
            new ContractorSignInRequest("chamara@lankabuild.lk", "StrongPassword123"));
        Assert.Equal(HttpStatusCode.OK, okSignIn.StatusCode);
        Assert.True(okSignIn.Headers.TryGetValues("Set-Cookie", out var cookies));
        Assert.Contains(cookies, c => c.StartsWith($"{SessionEndpoints.StandardRefreshCookie}=", StringComparison.Ordinal));

        var signInBody = await okSignIn.Content.ReadFromJsonAsync<ContractorSignInResponse>();
        Assert.NotNull(signInBody);
        Assert.True(signInBody.Ok);
        Assert.NotNull(signInBody.Session);
        Assert.Equal("/contractor/dashboard", signInBody.RedirectTo);
        Assert.False(string.IsNullOrWhiteSpace(signInBody.Session.AccessToken));

        // Lockout after 5 consecutive wrong password attempts
        for (var i = 0; i < 4; i++)
        {
            using var bad = await approvedClient.PostAsJsonAsync(
                "/v1/auth/sign-in",
                new ContractorSignInRequest("chamara@lankabuild.lk", "WrongPassword123"));
            Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);
        }

        using var fifthBad = await approvedClient.PostAsJsonAsync(
            "/v1/auth/sign-in",
            new ContractorSignInRequest("chamara@lankabuild.lk", "WrongPassword123"));
        Assert.Equal(HttpStatusCode.TooManyRequests, fifthBad.StatusCode);
    }

    [Fact]
    public async Task PasswordRecovery_StartAndComplete_UpdatesPasswordAndInvalidatesPriorSessions()
    {
        using var rsa = RSA.Create(3072);
        var otpSink = new CapturingOtpSink();
        var dbName = "ContractorReg_Recovery_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName, otpSink, approveSessionIssuance: true, rsa);
        using var client = factory.CreateClient();

        using var regResp = await client.PostAsJsonAsync("/v1/auth/contractor/register", ValidRegisterRequest());
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);
        using var verifyResp = await client.PostAsJsonAsync(
            "/v1/auth/mfa/verify",
            new ContractorVerifyOtpRequest("chamara@lankabuild.lk", otpSink.LastCode!));
        Assert.Equal(HttpStatusCode.OK, verifyResp.StatusCode);
        var firstSignIn = await verifyResp.Content.ReadFromJsonAsync<ContractorSignInResponse>();
        Assert.NotNull(firstSignIn?.Session?.AccessToken);

        using var startResp = await client.PostAsJsonAsync(
            "/v1/auth/recovery/start",
            new PasswordRecoveryStartRequest("chamara@lankabuild.lk"));
        Assert.Equal(HttpStatusCode.OK, startResp.StatusCode);
        Assert.Equal(2, otpSink.Deliveries.Count);
        var resetCode = otpSink.LastCode!;

        using var completeResp = await client.PostAsJsonAsync(
            "/v1/auth/recovery/complete",
            new PasswordRecoveryCompleteRequest("chamara@lankabuild.lk", resetCode, "UpdatedPassword123"));
        Assert.Equal(HttpStatusCode.OK, completeResp.StatusCode);

        // Old access token must be rejected because TokenVersion incremented and active sessions were revoked
        using var meWithOldToken = new HttpRequestMessage(HttpMethod.Get, "/v1/auth/me");
        meWithOldToken.Headers.Authorization = new AuthenticationHeaderValue("Bearer", firstSignIn!.Session!.AccessToken);
        using var oldMeResp = await client.SendAsync(meWithOldToken);
        Assert.Equal(HttpStatusCode.Unauthorized, oldMeResp.StatusCode);

        // Old password fails, new password succeeds
        using var oldPwResp = await client.PostAsJsonAsync(
            "/v1/auth/sign-in",
            new ContractorSignInRequest("chamara@lankabuild.lk", "StrongPassword123"));
        Assert.Equal(HttpStatusCode.Unauthorized, oldPwResp.StatusCode);

        using var newPwResp = await client.PostAsJsonAsync(
            "/v1/auth/sign-in",
            new ContractorSignInRequest("chamara@lankabuild.lk", "UpdatedPassword123"));
        Assert.Equal(HttpStatusCode.OK, newPwResp.StatusCode);
    }

    [Fact]
    public async Task PasswordRecovery_VerifyThenComplete_RejectsWrongOtpAndCurrentPasswordReuse()
    {
        using var rsa = RSA.Create(3072);
        var otpSink = new CapturingOtpSink();
        var dbName = "ContractorReg_RecoveryPolicy_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName, otpSink, approveSessionIssuance: true, rsa);
        using var client = factory.CreateClient();

        using var regResp = await client.PostAsJsonAsync("/v1/auth/contractor/register", ValidRegisterRequest());
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);
        using var verifyReg = await client.PostAsJsonAsync(
            "/v1/auth/mfa/verify",
            new ContractorVerifyOtpRequest("chamara@lankabuild.lk", otpSink.LastCode!));
        Assert.Equal(HttpStatusCode.OK, verifyReg.StatusCode);

        using var startResp = await client.PostAsJsonAsync(
            "/v1/auth/recovery/start",
            new PasswordRecoveryStartRequest("chamara@lankabuild.lk"));
        Assert.Equal(HttpStatusCode.OK, startResp.StatusCode);
        var resetCode = otpSink.LastCode!;

        // Wrong OTP must fail verify (password fields stay locked on client)
        using var badVerify = await client.PostAsJsonAsync(
            "/v1/auth/recovery/verify",
            new PasswordRecoveryVerifyRequest("chamara@lankabuild.lk", "000000"));
        Assert.Equal(HttpStatusCode.Unauthorized, badVerify.StatusCode);

        // Correct OTP unlocks step-2 without consuming the challenge
        using var goodVerify = await client.PostAsJsonAsync(
            "/v1/auth/recovery/verify",
            new PasswordRecoveryVerifyRequest("chamara@lankabuild.lk", resetCode));
        Assert.Equal(HttpStatusCode.OK, goodVerify.StatusCode);

        // Same as registered password must be rejected; OTP remains usable
        using var reuseResp = await client.PostAsJsonAsync(
            "/v1/auth/recovery/complete",
            new PasswordRecoveryCompleteRequest("chamara@lankabuild.lk", resetCode, "StrongPassword123"));
        Assert.Equal(HttpStatusCode.BadRequest, reuseResp.StatusCode);
        var reuseBody = await reuseResp.Content.ReadAsStringAsync();
        Assert.Contains("different from your current password", reuseBody, StringComparison.OrdinalIgnoreCase);

        // Different password succeeds with the same verified OTP
        using var completeResp = await client.PostAsJsonAsync(
            "/v1/auth/recovery/complete",
            new PasswordRecoveryCompleteRequest("chamara@lankabuild.lk", resetCode, "BrandNewPassword999"));
        Assert.Equal(HttpStatusCode.OK, completeResp.StatusCode);

        using var oldPwResp = await client.PostAsJsonAsync(
            "/v1/auth/sign-in",
            new ContractorSignInRequest("chamara@lankabuild.lk", "StrongPassword123"));
        Assert.Equal(HttpStatusCode.Unauthorized, oldPwResp.StatusCode);

        using var newPwResp = await client.PostAsJsonAsync(
            "/v1/auth/sign-in",
            new ContractorSignInRequest("chamara@lankabuild.lk", "BrandNewPassword999"));
        Assert.Equal(HttpStatusCode.OK, newPwResp.StatusCode);
    }

    [Fact]
    public async Task FirstLoginChangePassword_AllowsPendingChangeAndRefusesStandardActiveUser()
    {
        using var rsa = RSA.Create(3072);
        var otpSink = new CapturingOtpSink();
        var dbName = "ContractorReg_FirstLogin_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName, otpSink, approveSessionIssuance: true, rsa);
        using var client = factory.CreateClient();

        using var regResp = await client.PostAsJsonAsync("/v1/auth/contractor/register", ValidRegisterRequest());
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);
        var regBody = await regResp.Content.ReadFromJsonAsync<ContractorRegisterResponse>();
        Assert.NotNull(regBody?.UserId);

        using var verifyResp = await client.PostAsJsonAsync(
            "/v1/auth/mfa/verify",
            new ContractorVerifyOtpRequest("chamara@lankabuild.lk", otpSink.LastCode!));
        Assert.Equal(HttpStatusCode.OK, verifyResp.StatusCode);

        // Standard active user without MustChangePassword must be refused
        using var refusedResp = await client.PostAsJsonAsync(
            "/v1/auth/first-login/change-password",
            new FirstLoginChangePasswordRequest(regBody!.UserId!, "AnotherPassword123"));
        Assert.Equal(HttpStatusCode.Forbidden, refusedResp.StatusCode);

        // Flag user MustChangePassword = true (like admin-provisioned temporary password)
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var user = await db.Users.SingleAsync(u => u.Id == regBody.UserId);
            user.MustChangePassword = true;
            await db.SaveChangesAsync();
        }

        using var signInTemp = await client.PostAsJsonAsync(
            "/v1/auth/sign-in",
            new ContractorSignInRequest("chamara@lankabuild.lk", "StrongPassword123"));
        Assert.Equal(HttpStatusCode.OK, signInTemp.StatusCode);
        var tempBody = await signInTemp.Content.ReadFromJsonAsync<ContractorSignInResponse>();
        Assert.NotNull(tempBody);
        Assert.False(tempBody.Ok);
        Assert.True(tempBody.RequiresPasswordChange);

        using var changeResp = await client.PostAsJsonAsync(
            "/v1/auth/first-login/change-password",
            new FirstLoginChangePasswordRequest(regBody.UserId!, "PersonalSecret999"));
        Assert.Equal(HttpStatusCode.OK, changeResp.StatusCode);
        var changeBody = await changeResp.Content.ReadFromJsonAsync<ContractorSignInResponse>();
        Assert.NotNull(changeBody?.Session?.AccessToken);
        Assert.True(changeBody.Ok);
    }

    [Fact]
    public async Task StaffInvitation_LookupAndAccept_ActivatesSiteSupervisorAndIssuesSession()
    {
        using var rsa = RSA.Create(3072);
        var otpSink = new CapturingOtpSink();
        var dbName = "ContractorReg_Invite_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName, otpSink, approveSessionIssuance: true, rsa);
        using var client = factory.CreateClient();

        using var regResp = await client.PostAsJsonAsync("/v1/auth/contractor/register", ValidRegisterRequest());
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);
        var regBody = await regResp.Content.ReadFromJsonAsync<ContractorRegisterResponse>();
        Assert.NotNull(regBody?.OrganisationId);

        const string rawToken = "inv_live_site_supervisor_token_001";
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            db.Set<StaffInvitation>().Add(new StaffInvitation
            {
                Id = "inv_001",
                OrgId = regBody!.OrganisationId!,
                InvitedByUserId = regBody.UserId!,
                Email = "supervisor@lankabuild.lk",
                Phone = "+94 77 333 4444",
                Role = AccountCategories.SiteSupervisor,
                FullName = "Kasun Perera",
                Status = "Pending",
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(3),
                CreatedAt = DateTimeOffset.UtcNow,
                InviteTokenHash = SecretDigest.Sha256Hex(rawToken)
            });
            await db.SaveChangesAsync();
        }

        using var lookupResp = await client.GetAsync($"/v1/auth/supervisor-invitations/{rawToken}");
        Assert.Equal(HttpStatusCode.OK, lookupResp.StatusCode);
        var inviteDto = await lookupResp.Content.ReadFromJsonAsync<StaffInvitationDetailsResponse>();
        Assert.NotNull(inviteDto);
        Assert.Equal("PendingInvite", inviteDto.Status);
        Assert.Equal("supervisor@lankabuild.lk", inviteDto.InviteeEmail);

        using var acceptResp = await client.PostAsJsonAsync(
            "/v1/auth/supervisor-invitations/accept",
            new AcceptStaffInvitationRequest(rawToken, "Kasun Perera", "+94 77 333 4444", "SupervisorPass123"));
        Assert.Equal(HttpStatusCode.OK, acceptResp.StatusCode);
        var acceptBody = await acceptResp.Content.ReadFromJsonAsync<ContractorSignInResponse>();
        Assert.NotNull(acceptBody?.Session?.AccessToken);
        Assert.Equal(AccountCategories.SiteSupervisor, acceptBody.Session.User.Role);
        Assert.Equal("/supervisor/dashboard", acceptBody.RedirectTo);

        // /v1/auth/me works with the newly issued supervisor JWT
        using var meReq = new HttpRequestMessage(HttpMethod.Get, "/v1/auth/me");
        meReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acceptBody.Session.AccessToken);
        using var meResp = await client.SendAsync(meReq);
        Assert.Equal(HttpStatusCode.OK, meResp.StatusCode);
        var meDto = await meResp.Content.ReadFromJsonAsync<ContractorAuthUserDto>();
        Assert.NotNull(meDto);
        Assert.Equal("supervisor@lankabuild.lk", meDto.Email);
        Assert.Equal(regBody.OrganisationId, meDto.OrganisationId);

        // Replay of already accepted invitation token is rejected
        using var replayResp = await client.PostAsJsonAsync(
            "/v1/auth/supervisor-invitations/accept",
            new AcceptStaffInvitationRequest(rawToken, "Kasun Perera", "+94 77 333 4444", "SupervisorPass123"));
        Assert.Equal(HttpStatusCode.Conflict, replayResp.StatusCode);
    }

    [Fact]
    public async Task GoogleOnboardingComplete_RedeemsTicketCreatesOrgAndIssuesSession_AndRejectsReplay()
    {
        using var rsa = RSA.Create(3072);
        using var googleRsa = RSA.Create(2048);
        var otpSink = new CapturingOtpSink();
        var dbName = "ContractorReg_GoogleOnboard_" + Guid.NewGuid().ToString("N");

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnectionString);
            builder.UseSetting("BuildZync:Session:AllowedOrigins:0", AllowedOrigin);
            builder.UseSetting("BuildZync:GoogleOidc:Issuer", "https://accounts.google.com");
            builder.UseSetting("BuildZync:GoogleOidc:OwnerFlutterAudience", "owner-client.apps.googleusercontent.com");
            builder.UseSetting("BuildZync:GoogleOidc:ContractorAngularAudience", "contractor-client.apps.googleusercontent.com");
            builder.UseSetting("BuildZync:GoogleOidc:UseInMemoryAttemptStore", "true");
            builder.UseEnvironment("Development");
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<DbContextOptions<BuildZyncDbContext>>();
                services.RemoveAll<BuildZyncDbContext>();
                services.AddScoped(_ => new BuildZyncDbContext(
                    new DbContextOptionsBuilder<BuildZyncDbContext>()
                        .UseInMemoryDatabase(dbName)
                        .Options));

                services.RemoveAll<IOtpNotificationSink>();
                services.AddSingleton<IOtpNotificationSink>(otpSink);
                services.RemoveAll<IGoogleIdTokenAuthenticator>();
                services.AddSingleton<IGoogleIdTokenAuthenticator>(
                    new IdentityModelGoogleIdTokenAuthenticator(["https://accounts.google.com"], [googleRsa]));

                var gate = new TestSessionIssuanceGate(true);
                var keyProvider = new StaticTestKeyProvider(rsa);
                services.RemoveAll<ISessionIssuanceGate>();
                services.AddSingleton<ISessionIssuanceGate>(gate);
                services.RemoveAll<IBuildZyncSigningKeyProvider>();
                services.AddSingleton<IBuildZyncSigningKeyProvider>(keyProvider);
                services.AddBuildZyncJwtBearerAuthentication(Issuer, keyProvider);
                services.RemoveAll<BuildZyncAccessTokenIssuer>();
                services.AddSingleton(new BuildZyncAccessTokenIssuer(Issuer, keyProvider, gate));
            });
        });

        using var client = factory.CreateClient();
        using var attemptResp = await client.PostAsJsonAsync(
            "/v1/auth/google/attempts",
            new GoogleAttemptRequest("AngularContractor", "CONTRACTOR_PM"));
        Assert.Equal(HttpStatusCode.Created, attemptResp.StatusCode);
        var attempt = await attemptResp.Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        Assert.NotNull(attempt);

        var now = DateTimeOffset.UtcNow;
        var idToken = GoogleIdTokenFixtureSigner.CreateToken(
            googleRsa,
            issuer: "https://accounts.google.com",
            audience: "contractor-client.apps.googleusercontent.com",
            subject: "google-sub-onboard-001",
            nonce: attempt!.Nonce,
            email: "googlepm@lankabuild.lk",
            issuedAt: now.AddSeconds(-5),
            expires: now.AddMinutes(10));

        using var exchangeResp = await client.PostAsJsonAsync(
            "/v1/auth/google/exchange",
            new GoogleExchangeRequest(attempt.AttemptId, attempt.State, "AngularContractor", new GoogleProofDto(IdToken: idToken)));
        Assert.Equal(HttpStatusCode.OK, exchangeResp.StatusCode);
        var exchangeBody = await exchangeResp.Content.ReadFromJsonAsync<GoogleExchangeResult>();
        Assert.NotNull(exchangeBody);
        Assert.Equal("OnboardingRequired", exchangeBody.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(exchangeBody.OnboardingTicket));

        using var completeResp = await client.PostAsJsonAsync(
            "/v1/auth/google/onboarding/complete",
            new GoogleCompleteOnboardingRequest(
                OnboardingTicket: exchangeBody.OnboardingTicket!,
                FullName: "Nimal Google PM",
                LegalCompanyName: "Serendib Builders (Pvt) Ltd",
                District: "Kandy",
                Phone: "+94 77 555 6666",
                BusinessRegNo: "PV-GOOGLE-77",
                CidaGrade: "C3",
                ClientPlatform: "AngularContractor"));
        Assert.Equal(HttpStatusCode.OK, completeResp.StatusCode);
        var session = await completeResp.Content.ReadFromJsonAsync<ContractorAuthSessionDto>();
        Assert.NotNull(session);
        Assert.False(string.IsNullOrWhiteSpace(session.AccessToken));
        Assert.Equal("googlepm@lankabuild.lk", session.User.Email);

        // Replaying the same onboarding ticket must be rejected
        using var replayResp = await client.PostAsJsonAsync(
            "/v1/auth/google/onboarding/complete",
            new GoogleCompleteOnboardingRequest(
                OnboardingTicket: exchangeBody.OnboardingTicket!,
                FullName: "Nimal Google PM",
                LegalCompanyName: "Serendib Builders (Pvt) Ltd",
                District: "Kandy",
                Phone: "+94 77 555 6666",
                BusinessRegNo: "PV-GOOGLE-78",
                CidaGrade: "C3",
                ClientPlatform: "AngularContractor"));
        Assert.Equal(HttpStatusCode.BadRequest, replayResp.StatusCode);
    }

    [Fact]
    public void DevelopmentUserSecretsSigningKeyProvider_Accepts3072BitPemAndRejectsWeakKey()
    {
        using var strongRsa = RSA.Create(3072);
        var strongPem = strongRsa.ExportPkcs8PrivateKeyPem();
        using var provider = new DevelopmentUserSecretsSigningKeyProvider(strongPem);
        var material = provider.GetCurrentSigningMaterial();
        Assert.Equal(3072, material.RsaKeySizeBits);
        Assert.StartsWith("dev-rsa-", material.KeyId, StringComparison.Ordinal);

        using var weakRsa = RSA.Create(2048);
        var weakPem = weakRsa.ExportPkcs8PrivateKeyPem();
        Assert.Throws<InvalidOperationException>(() => new DevelopmentUserSecretsSigningKeyProvider(weakPem));
    }

    [Fact]
    public async Task AdminAuth_SignInIssuesMfaChallenge_VerifyIssuesAdminCookieAndMfaJwt_AndSupportsRecovery()
    {
        using var rsa = RSA.Create(3072);
        var otpSink = new CapturingOtpSink();
        var dbName = "ContractorReg_AdminMfa_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName, otpSink, approveSessionIssuance: true, rsa);
        using var client = factory.CreateClient();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<IContractorPasswordHasher>();
            db.Users.Add(new User
            {
                Id = "usr_admin_m103",
                FullName = "Platform Security Admin",
                Email = "secadmin@buildzync.lk",
                Phone = "+94 77 999 0000",
                PasswordHash = hasher.HashPassword("AdminSecret123!"),
                AccountCategory = AccountCategories.PlatformAdmin,
                AccountState = AccountStates.Active,
                MfaEnabled = false,
                TokenVersion = 1,
                RegisteredAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }

        // 1. Admin sign-in never returns session or cookies; returns AdminMfaChallengeResponse
        using var signInResp = await client.PostAsJsonAsync(
            "/v1/auth/sign-in",
            new ContractorSignInRequest("secadmin@buildzync.lk", "AdminSecret123!"));
        Assert.Equal(HttpStatusCode.OK, signInResp.StatusCode);
        Assert.False(signInResp.Headers.Contains("Set-Cookie"));
        var challenge = await signInResp.Content.ReadFromJsonAsync<AdminMfaChallengeResponse>();
        Assert.NotNull(challenge);
        Assert.False(string.IsNullOrWhiteSpace(challenge.ChallengeId));
        Assert.Equal("s***@buildzync.lk", challenge.MaskedEmail);
        var firstCode = otpSink.LastCode!;

        // 2. Resend MFA challenge invalidates old code and issues a fresh one
        using var resendResp = await client.PostAsJsonAsync(
            "/v1/auth/mfa/verify",
            new ContractorVerifyOtpRequest(ChallengeId: challenge.ChallengeId, Action: "resend"));
        Assert.Equal(HttpStatusCode.OK, resendResp.StatusCode);
        var resentChallenge = await resendResp.Content.ReadFromJsonAsync<AdminMfaChallengeResponse>();
        Assert.NotNull(resentChallenge);
        Assert.NotEqual(challenge.ChallengeId, resentChallenge.ChallengeId);
        var freshCode = otpSink.LastCode!;

        if (!string.Equals(firstCode, freshCode, StringComparison.Ordinal))
        {
            using var oldResp = await client.PostAsJsonAsync(
                "/v1/auth/mfa/verify",
                new ContractorVerifyOtpRequest(ChallengeId: challenge.ChallengeId, Code: firstCode));
            Assert.Equal(HttpStatusCode.Unauthorized, oldResp.StatusCode);
        }

        // 3. Valid MFA verification issues AdminSessionContext + buildzync_admin_refresh cookie + amr=mfa JWT
        using var verifyResp = await client.PostAsJsonAsync(
            "/v1/auth/mfa/verify",
            new ContractorVerifyOtpRequest(ChallengeId: resentChallenge.ChallengeId, Code: freshCode));
        Assert.Equal(HttpStatusCode.OK, verifyResp.StatusCode);
        Assert.True(verifyResp.Headers.TryGetValues("Set-Cookie", out var cookieHeaders));
        var cookies = cookieHeaders.ToList();
        Assert.Contains(cookies, c => c.StartsWith($"{SessionEndpoints.AdminRefreshCookie}=", StringComparison.Ordinal));
        Assert.Contains(cookies, c => c.StartsWith($"{SessionEndpoints.CsrfCookieName}=", StringComparison.Ordinal));

        var adminSession = await verifyResp.Content.ReadFromJsonAsync<AdminSessionContextResponse>();
        Assert.NotNull(adminSession);
        Assert.True(adminSession.MfaVerified);
        Assert.Equal(AccountCategories.PlatformAdmin, adminSession.Role);
        Assert.False(string.IsNullOrWhiteSpace(adminSession.AccessToken));

        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(adminSession.AccessToken);
        Assert.Equal("mfa", jwt.GetClaim("amr")?.Value);

        // 4. Admin recovery using `recoveryCode` property succeeds and increments TokenVersion
        using var recStart = await client.PostAsJsonAsync(
            "/v1/auth/recovery/start",
            new PasswordRecoveryStartRequest("secadmin@buildzync.lk"));
        Assert.Equal(HttpStatusCode.OK, recStart.StatusCode);
        var recoveryCode = otpSink.LastCode!;

        using var recComplete = await client.PostAsJsonAsync(
            "/v1/auth/recovery/complete",
            new PasswordRecoveryCompleteRequest("secadmin@buildzync.lk", Code: null, NewPassword: "AdminUpdated999!", RecoveryCode: recoveryCode));
        Assert.Equal(HttpStatusCode.OK, recComplete.StatusCode);

        using var oldMeReq = new HttpRequestMessage(HttpMethod.Get, "/v1/me");
        oldMeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminSession.AccessToken);
        using var oldMeResp = await client.SendAsync(oldMeReq);
        Assert.Equal(HttpStatusCode.Unauthorized, oldMeResp.StatusCode);
    }

    [Fact]
    public async Task OwnerMobileAndMeEndpoints_IssueFlatSessionSupportProfileUpdateAndProtectLinkedIdentity()
    {
        using var rsa = RSA.Create(3072);
        var otpSink = new CapturingOtpSink();
        var dbName = "ContractorReg_OwnerMe_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName, otpSink, approveSessionIssuance: true, rsa);
        using var client = factory.CreateClient();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<IContractorPasswordHasher>();
            db.Users.Add(new User
            {
                Id = "usr_owner_m109",
                FullName = "Sunil Owner",
                Email = "sunil.owner@buildzync.lk",
                Phone = "+94 77 111 0000",
                Address = "Colombo",
                PreferredLocale = "en",
                PasswordHash = hasher.HashPassword("OwnerPass123!"),
                AccountCategory = AccountCategories.ProjectOwner,
                AccountState = AccountStates.Active,
                TokenVersion = 1,
                RegisteredAt = DateTimeOffset.UtcNow
            });
            db.Set<UserExternalIdentity>().Add(new UserExternalIdentity
            {
                Id = "idn_owner_google_1",
                UserId = "usr_owner_m109",
                ProviderCode = "google",
                Issuer = "https://accounts.google.com",
                Subject = "google-sub-owner-999",
                EmailAtLink = "sunil.owner@buildzync.lk",
                LinkMethod = "oidc_onboarding",
                LinkedAt = DateTimeOffset.UtcNow,
                LinkStatus = "Active"
            });
            await db.SaveChangesAsync();
        }

        // 1. ProjectOwner sign-in without AngularContractor returns flat MobileOwnerSessionResponse (Flutter contract)
        using var signInResp = await client.PostAsJsonAsync(
            "/v1/auth/sign-in",
            new ContractorSignInRequest("sunil.owner@buildzync.lk", "OwnerPass123!"));
        Assert.Equal(HttpStatusCode.OK, signInResp.StatusCode);
        Assert.False(signInResp.Headers.Contains("Set-Cookie"));
        var mobileSession = await signInResp.Content.ReadFromJsonAsync<MobileOwnerSessionResponse>();
        Assert.NotNull(mobileSession);
        Assert.Equal("usr_owner_m109", mobileSession.UserId);
        Assert.Equal("OWNER", mobileSession.UserCategory);
        Assert.Equal(64, mobileSession.RefreshToken.Length);

        // 2. GET /v1/me + PATCH /v1/me work seamlessly for Flutter ProfileRepositoryImpl
        using var patchReq = new HttpRequestMessage(HttpMethod.Patch, "/v1/me")
        {
            Content = JsonContent.Create(new UpdateMyProfileRequest(
                Name: "Sunil Owner Updated",
                Phone: "+94 77 222 0000",
                District: "Gampaha",
                PreferredLocale: "ta"))
        };
        patchReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", mobileSession.AccessToken);
        using var patchResp = await client.SendAsync(patchReq);
        Assert.Equal(HttpStatusCode.OK, patchResp.StatusCode);
        var updatedProfile = await patchResp.Content.ReadFromJsonAsync<ContractorAuthUserDto>();
        Assert.NotNull(updatedProfile);
        Assert.Equal("Sunil Owner Updated", updatedProfile.FullName);
        Assert.Equal("Gampaha", updatedProfile.District);
        Assert.Equal("ta", updatedProfile.PreferredLanguage);

        // 3. Linked identities endpoint lists Google link; deleting it succeeds because PasswordHash exists
        using var linksReq = new HttpRequestMessage(HttpMethod.Get, "/v1/me/linked-identities");
        linksReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", mobileSession.AccessToken);
        using var linksResp = await client.SendAsync(linksReq);
        Assert.Equal(HttpStatusCode.OK, linksResp.StatusCode);
        var links = await linksResp.Content.ReadFromJsonAsync<List<LinkedExternalIdentityDto>>();
        Assert.NotNull(links);
        Assert.Single(links);

        using var delReq = new HttpRequestMessage(HttpMethod.Delete, "/v1/me/linked-identities/idn_owner_google_1");
        delReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", mobileSession.AccessToken);
        using var delResp = await client.SendAsync(delReq);
        Assert.Equal(HttpStatusCode.NoContent, delResp.StatusCode);
    }

    [Fact]
    public async Task OwnerEmailRegistration_ResendOtp_VerifyReturnsMobileSession_AndRecoveryResetsPassword()
    {
        using var rsa = RSA.Create(3072);
        var otpSink = new CapturingOtpSink();
        var dbName = "OwnerReg_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName, otpSink, approveSessionIssuance: true, rsa: rsa);
        using var client = factory.CreateClient();

        // 1. Register Project Owner account with email & password -> triggers 6-digit OTP
        using var regResp = await client.PostAsJsonAsync(
            "/v1/auth/owner/register",
            new OwnerRegisterRequest(
                FullName: "Nimal Jayawardena",
                Email: "nimal.owner@buildzync.lk",
                Password: "OwnerSecret123!",
                Phone: "+94 77 555 8899",
                District: "Kandy"));
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);
        var regBody = await regResp.Content.ReadFromJsonAsync<ContractorRegisterResponse>();
        Assert.NotNull(regBody);
        Assert.True(regBody!.Ok);
        Assert.True(regBody.RequiresOtp);
        Assert.Equal("nimal.owner@buildzync.lk", regBody.Email);

        var initialOtp = otpSink.LastCode;
        Assert.NotNull(initialOtp);

        // 2. Resend OTP issues fresh code
        using var resendResp = await client.PostAsJsonAsync(
            "/v1/auth/owner/resend-otp",
            new ContractorResendOtpRequest("nimal.owner@buildzync.lk"));
        Assert.Equal(HttpStatusCode.OK, resendResp.StatusCode);
        var freshOtp = otpSink.LastCode;
        Assert.NotNull(freshOtp);

        // 3. Verify OTP returns MobileOwnerSessionResponse directly for FlutterOwner
        using var verifyResp = await client.PostAsJsonAsync(
            "/v1/auth/mfa/verify",
            new ContractorVerifyOtpRequest(
                Email: "nimal.owner@buildzync.lk",
                Code: freshOtp,
                ClientPlatform: "FlutterOwner"));
        Assert.Equal(HttpStatusCode.OK, verifyResp.StatusCode);
        var mobileSession = await verifyResp.Content.ReadFromJsonAsync<MobileOwnerSessionResponse>();
        Assert.NotNull(mobileSession);
        Assert.Equal("OWNER", mobileSession!.UserCategory);
        Assert.Equal("nimal.owner@buildzync.lk", mobileSession.Email);
        Assert.False(string.IsNullOrWhiteSpace(mobileSession.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(mobileSession.RefreshToken));

        // 4. Forgot Password OTP recovery resets password and allows sign-in with new password
        using var recStartResp = await client.PostAsJsonAsync(
            "/v1/auth/recovery/start",
            new PasswordRecoveryStartRequest("nimal.owner@buildzync.lk"));
        Assert.Equal(HttpStatusCode.OK, recStartResp.StatusCode);
        var recoveryOtp = otpSink.LastCode;
        Assert.NotNull(recoveryOtp);

        using var recCompleteResp = await client.PostAsJsonAsync(
            "/v1/auth/recovery/complete",
            new PasswordRecoveryCompleteRequest("nimal.owner@buildzync.lk", recoveryOtp, "UpdatedOwner999!"));
        Assert.Equal(HttpStatusCode.OK, recCompleteResp.StatusCode);

        using var newSignInResp = await client.PostAsJsonAsync(
            "/v1/auth/sign-in",
            new ContractorSignInRequest("nimal.owner@buildzync.lk", "UpdatedOwner999!", "FlutterOwner"));
        Assert.Equal(HttpStatusCode.OK, newSignInResp.StatusCode);
        var newSession = await newSignInResp.Content.ReadFromJsonAsync<MobileOwnerSessionResponse>();
        Assert.NotNull(newSession);
        Assert.False(string.IsNullOrWhiteSpace(newSession!.AccessToken));
    }

    [Fact]
    public async Task DevelopmentAdminSeeder_SeedsMfaEnabledPlatformAdmin_OnlyInDevelopmentDirectHost()
    {
        var otpSink = new CapturingOtpSink();
        var dbName = "AdminSeed_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName, otpSink, approveSessionIssuance: false);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["BuildZync:LocalDev:AdminSeed:Email"] = "dev.admin@buildzync.lk",
                ["BuildZync:LocalDev:AdminSeed:Password"] = "AdminDevPass123!"
            })
            .Build();

        var prodEnv = new Microsoft.Extensions.Hosting.Internal.HostingEnvironment { EnvironmentName = Microsoft.Extensions.Hosting.Environments.Production };
        await DevelopmentAdminSeeder.SeedIfConfiguredAsync(factory.Services, prodEnv, config, isDirectApiHost: true);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            Assert.False(await db.Users.AnyAsync(u => u.Email == "dev.admin@buildzync.lk"));
        }

        var devEnv = new Microsoft.Extensions.Hosting.Internal.HostingEnvironment { EnvironmentName = Microsoft.Extensions.Hosting.Environments.Development };
        await DevelopmentAdminSeeder.SeedIfConfiguredAsync(factory.Services, devEnv, config, isDirectApiHost: true);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var admin = await db.Users.SingleOrDefaultAsync(u => u.Email == "dev.admin@buildzync.lk");
            Assert.NotNull(admin);
            Assert.Equal(AccountCategories.PlatformAdmin, admin!.AccountCategory);
            Assert.Equal(AccountStates.Active, admin.AccountState);
            Assert.True(admin.MfaEnabled);
        }

        // Seeded admin immediately goes through mandatory MFA email OTP on sign-in
        using var client = factory.CreateClient();
        using var adminSignIn = await client.PostAsJsonAsync(
            "/v1/auth/sign-in",
            new ContractorSignInRequest("dev.admin@buildzync.lk", "AdminDevPass123!"));
        Assert.Equal(HttpStatusCode.OK, adminSignIn.StatusCode);
        var challenge = await adminSignIn.Content.ReadFromJsonAsync<AdminMfaChallengeResponse>();
        Assert.NotNull(challenge);
        Assert.NotNull(otpSink.LastCode);

        // Updating user-secrets AdminSeed password & full name syncs onto the existing PlatformAdmin record
        var updatedConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["BuildZync:LocalDev:AdminSeed:Email"] = "dev.admin@buildzync.lk",
                ["BuildZync:LocalDev:AdminSeed:Password"] = "RotatedAdminPass456!",
                ["BuildZync:LocalDev:AdminSeed:FullName"] = "Rotated Platform Admin"
            })
            .Build();
        await DevelopmentAdminSeeder.SeedIfConfiguredAsync(factory.Services, devEnv, updatedConfig, isDirectApiHost: true);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var admin = await db.Users.SingleAsync(u => u.Email == "dev.admin@buildzync.lk");
            Assert.Equal("Rotated Platform Admin", admin.FullName);
        }

        using var rotatedSignIn = await client.PostAsJsonAsync(
            "/v1/auth/sign-in",
            new ContractorSignInRequest("dev.admin@buildzync.lk", "RotatedAdminPass456!"));
        Assert.Equal(HttpStatusCode.OK, rotatedSignIn.StatusCode);
    }

    [Fact]
    public async Task ContractorPm_RegistersSupervisor_SendsInvitationEmailLink_AndSupervisorActivatesAccount()
    {
        using var rsa = RSA.Create(3072);
        var otpSink = new CapturingOtpSink();
        var dbName = "PmSupervisorInvite_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName, otpSink, approveSessionIssuance: true, rsa);
        using var client = factory.CreateClient();

        // 1. Register & activate a Contractor PM
        using var regResp = await client.PostAsJsonAsync(
            "/v1/auth/contractor/register",
            ValidRegisterRequest(email: "pm.vcxx@buildzync.lk", brn: "PV-VCXX-01"));
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);

        var regOtp = otpSink.LastCode;
        Assert.NotNull(regOtp);

        using var verifyResp = await client.PostAsJsonAsync(
            "/v1/auth/mfa/verify",
            new ContractorVerifyOtpRequest("pm.vcxx@buildzync.lk", regOtp, "AngularContractor"));
        Assert.Equal(HttpStatusCode.OK, verifyResp.StatusCode);
        var pmSignIn = await verifyResp.Content.ReadFromJsonAsync<ContractorSignInResponse>();
        Assert.NotNull(pmSignIn?.Session?.AccessToken);

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", pmSignIn!.Session!.AccessToken);
        client.DefaultRequestHeaders.Add("Origin", AllowedOrigin);

        // 2. Contractor PM registers a Site Supervisor -> persists StaffInvitation & dispatches email URL
        using var inviteResp = await client.PostAsJsonAsync(
            "/v1/contractor/supervisors/invite",
            new CreateStaffInvitationRequest(
                FullName: "Kamal Supervisor",
                Email: "kamal.sup@buildzync.lk",
                PhoneNumber: "+94773218844",
                Role: "SiteSupervisor",
                AssignedProjectIds: ["proj-active-001"],
                ScopePreset: "full-execution"));
        Assert.Equal(HttpStatusCode.OK, inviteResp.StatusCode);
        var createdInvite = await inviteResp.Content.ReadFromJsonAsync<CreateStaffInvitationResponse>();
        Assert.NotNull(createdInvite);
        Assert.True(createdInvite!.Ok);
        Assert.NotNull(createdInvite.Supervisor);
        Assert.Equal("PendingInvite", createdInvite.Supervisor!.Status);
        Assert.Equal("kamal.sup@buildzync.lk", otpSink.LastInvitedEmail);
        Assert.NotNull(otpSink.LastActivationUrl);
        Assert.StartsWith($"{AllowedOrigin}/staff-invite/", otpSink.LastActivationUrl, StringComparison.Ordinal);

        // 3. Directory lists pending invitation
        using var listBefore = await client.GetAsync("/v1/contractor/supervisors");
        Assert.Equal(HttpStatusCode.OK, listBefore.StatusCode);
        var dirBefore = await listBefore.Content.ReadFromJsonAsync<ContractorStaffDirectoryResponse>();
        Assert.NotNull(dirBefore);
        var pendingRow = Assert.Single(dirBefore!.Supervisors);
        Assert.Equal("PendingInvite", pendingRow.Status);

        // 4. Supervisor opens emailed link -> token lookup + password setup activation
        var rawToken = Uri.UnescapeDataString(otpSink.LastActivationUrl!.Split("/staff-invite/")[1]);
        using var lookupResp = await client.GetAsync($"/v1/auth/supervisor-invitations/{Uri.EscapeDataString(rawToken)}");
        Assert.Equal(HttpStatusCode.OK, lookupResp.StatusCode);
        var lookup = await lookupResp.Content.ReadFromJsonAsync<StaffInvitationDetailsResponse>();
        Assert.NotNull(lookup);
        Assert.Equal("PendingInvite", lookup!.Status);
        Assert.Equal("Lanka Precision Builders (Pvt) Ltd", lookup.OrgName);

        using var anonClient = factory.CreateClient();
        using var acceptResp = await anonClient.PostAsJsonAsync(
            "/v1/auth/supervisor-invitations/accept",
            new AcceptStaffInvitationRequest(
                Token: rawToken,
                FullName: "Kamal Supervisor",
                Phone: "+94773218844",
                Password: "SupervisorPass123!"));
        Assert.Equal(HttpStatusCode.OK, acceptResp.StatusCode);
        var supSignIn = await acceptResp.Content.ReadFromJsonAsync<ContractorSignInResponse>();
        Assert.NotNull(supSignIn?.Session);
        Assert.Equal(AccountCategories.SiteSupervisor, supSignIn!.Session!.User.Role);
        Assert.Equal("kamal.sup@buildzync.lk", supSignIn.Session.User.Email);

        // 5. PM directory now shows Supervisor as Active
        using var listAfter = await client.GetAsync("/v1/contractor/supervisors");
        Assert.Equal(HttpStatusCode.OK, listAfter.StatusCode);
        var dirAfter = await listAfter.Content.ReadFromJsonAsync<ContractorStaffDirectoryResponse>();
        Assert.NotNull(dirAfter);
        var activeRow = Assert.Single(dirAfter!.Supervisors);
        Assert.Equal("Active", activeRow.Status);
        Assert.NotNull(activeRow.UserId);
    }

    [Fact]
    public async Task AdminMfa_WritesRedactedAuditEvents_BlocksResendOnThrottledOrConsumedChallenge_AndRejectsNonAdminGovernance()
    {
        using var rsa = RSA.Create(3072);
        var otpSink = new CapturingOtpSink();
        var dbName = "AdminMfaAudit_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName, otpSink, approveSessionIssuance: true, rsa);
        using var client = factory.CreateClient();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<IContractorPasswordHasher>();
            db.Users.AddRange(
                new User
                {
                    Id = "usr_admin_audit_1",
                    FullName = "Audit Security Admin",
                    Email = "audit.admin@buildzync.lk",
                    Phone = "+94 77 100 9000",
                    PasswordHash = hasher.HashPassword("AdminAuditPass123!"),
                    AccountCategory = AccountCategories.PlatformAdmin,
                    AccountState = AccountStates.Active,
                    MfaEnabled = true,
                    TokenVersion = 1,
                    RegisteredAt = DateTimeOffset.UtcNow
                },
                new User
                {
                    Id = "usr_owner_neg_1",
                    FullName = "NonAdmin Owner",
                    Email = "owner.neg@buildzync.lk",
                    Phone = "+94 77 100 9001",
                    PasswordHash = hasher.HashPassword("OwnerNegPass123!"),
                    AccountCategory = AccountCategories.ProjectOwner,
                    AccountState = AccountStates.Active,
                    TokenVersion = 1,
                    RegisteredAt = DateTimeOffset.UtcNow
                });
            await db.SaveChangesAsync();
        }

        // 1. Failed password is audited without secret disclosure
        using var badSignIn = await client.PostAsJsonAsync(
            "/v1/auth/sign-in",
            new ContractorSignInRequest("audit.admin@buildzync.lk", "WrongAdminPass!"));
        Assert.Equal(HttpStatusCode.Unauthorized, badSignIn.StatusCode);

        // 2. Valid credentials issue MFA challenge #1
        using var signIn1 = await client.PostAsJsonAsync(
            "/v1/auth/sign-in",
            new ContractorSignInRequest("audit.admin@buildzync.lk", "AdminAuditPass123!"));
        Assert.Equal(HttpStatusCode.OK, signIn1.StatusCode);
        var ch1 = (await signIn1.Content.ReadFromJsonAsync<AdminMfaChallengeResponse>())!;
        var ch1Otp = otpSink.LastCode!;

        // 3. Five wrong MFA codes throttle ch1 -> resend must also reject (429) rather than resetting attempts
        var wrongCode = ch1Otp == "000000" ? "111111" : "000000";
        for (var i = 1; i <= 5; i++)
        {
            using var failMfa = await client.PostAsJsonAsync(
                "/v1/auth/mfa/verify",
                new ContractorVerifyOtpRequest(ChallengeId: ch1.ChallengeId, Code: wrongCode));
            Assert.Equal(i < 5 ? HttpStatusCode.Unauthorized : HttpStatusCode.TooManyRequests, failMfa.StatusCode);
        }

        using var resendThrottled = await client.PostAsJsonAsync(
            "/v1/auth/mfa/verify",
            new ContractorVerifyOtpRequest(ChallengeId: ch1.ChallengeId, Action: "resend"));
        Assert.Equal(HttpStatusCode.TooManyRequests, resendThrottled.StatusCode);

        // 4. Fresh sign-in -> valid MFA verify -> resend on consumed challenge rejects
        using var signIn2 = await client.PostAsJsonAsync(
            "/v1/auth/sign-in",
            new ContractorSignInRequest("audit.admin@buildzync.lk", "AdminAuditPass123!"));
        Assert.Equal(HttpStatusCode.OK, signIn2.StatusCode);
        var ch2 = (await signIn2.Content.ReadFromJsonAsync<AdminMfaChallengeResponse>())!;
        var ch2Otp = otpSink.LastCode!;

        using var verifyOk = await client.PostAsJsonAsync(
            "/v1/auth/mfa/verify",
            new ContractorVerifyOtpRequest(ChallengeId: ch2.ChallengeId, Code: ch2Otp));
        Assert.Equal(HttpStatusCode.OK, verifyOk.StatusCode);
        var adminSession = (await verifyOk.Content.ReadFromJsonAsync<AdminSessionContextResponse>())!;

        using var resendConsumed = await client.PostAsJsonAsync(
            "/v1/auth/mfa/verify",
            new ContractorVerifyOtpRequest(ChallengeId: ch2.ChallengeId, Action: "resend"));
        Assert.Equal(HttpStatusCode.Unauthorized, resendConsumed.StatusCode);

        // 5. Verified Admin reads audit logs and confirms redacted MFA events without secret leakage
        using var auditReq = new HttpRequestMessage(HttpMethod.Get, "/v1/admin/audit-logs");
        auditReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminSession.AccessToken);
        using var auditResp = await client.SendAsync(auditReq);
        Assert.Equal(HttpStatusCode.OK, auditResp.StatusCode);
        var auditJson = await auditResp.Content.ReadAsStringAsync();
        Assert.Contains("AdminSignInRejected", auditJson, StringComparison.Ordinal);
        Assert.Contains("AdminMfaChallengeIssued", auditJson, StringComparison.Ordinal);
        Assert.Contains("AdminMfaRejected", auditJson, StringComparison.Ordinal);
        Assert.Contains("AdminMfaResendRejected", auditJson, StringComparison.Ordinal);
        Assert.Contains("AdminMfaVerified", auditJson, StringComparison.Ordinal);
        Assert.DoesNotContain(ch1Otp, auditJson, StringComparison.Ordinal);
        Assert.DoesNotContain(ch2Otp, auditJson, StringComparison.Ordinal);
        Assert.DoesNotContain("AdminAuditPass123!", auditJson, StringComparison.Ordinal);

        // 6. Owner JWT is forbidden from Admin governance audit and dashboard routes (403)
        using var ownerSignIn = await client.PostAsJsonAsync(
            "/v1/auth/sign-in",
            new ContractorSignInRequest("owner.neg@buildzync.lk", "OwnerNegPass123!", "FlutterOwner"));
        Assert.Equal(HttpStatusCode.OK, ownerSignIn.StatusCode);
        var ownerToken = (await ownerSignIn.Content.ReadFromJsonAsync<MobileOwnerSessionResponse>())!.AccessToken;

        using var ownerAuditReq = new HttpRequestMessage(HttpMethod.Get, "/v1/admin/audit-logs");
        ownerAuditReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        using var ownerAuditResp = await client.SendAsync(ownerAuditReq);
        Assert.Equal(HttpStatusCode.Forbidden, ownerAuditResp.StatusCode);

        using var ownerDashReq = new HttpRequestMessage(HttpMethod.Get, "/v1/admin/dashboard");
        ownerDashReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        using var ownerDashResp = await client.SendAsync(ownerDashReq);
        Assert.Equal(HttpStatusCode.Forbidden, ownerDashResp.StatusCode);
    }

    [Fact]
    public async Task AuthenticatedOwner_LinksGoogleIdentityExplicitly_AndRejectsDuplicateSubjectAcrossAccounts()
    {
        using var sessionRsa = RSA.Create(3072);
        using var googleRsa = RSA.Create(2048);
        var otpSink = new CapturingOtpSink();
        var dbName = "GoogleExplicitLink_" + Guid.NewGuid().ToString("N");
        const string ownerAudience = "flutter-owner-link-test.apps.googleusercontent.com";

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnectionString);
            builder.UseSetting("BuildZync:GoogleOidc:Issuer", "https://accounts.google.com");
            builder.UseSetting("BuildZync:GoogleOidc:OwnerFlutterAudience", ownerAudience);
            builder.UseSetting("BuildZync:GoogleOidc:UseInMemoryAttemptStore", "true");
            builder.UseEnvironment("Development");
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<DbContextOptions<BuildZyncDbContext>>();
                services.RemoveAll<BuildZyncDbContext>();
                services.AddScoped(_ => new BuildZyncDbContext(
                    new DbContextOptionsBuilder<BuildZyncDbContext>().UseInMemoryDatabase(dbName).Options));
                services.RemoveAll<IOtpNotificationSink>();
                services.AddSingleton<IOtpNotificationSink>(otpSink);
                services.RemoveAll<IGoogleIdTokenAuthenticator>();
                services.AddSingleton<IGoogleIdTokenAuthenticator>(
                    new IdentityModelGoogleIdTokenAuthenticator(["https://accounts.google.com"], [googleRsa]));
                var gate = new TestSessionIssuanceGate(true);
                services.RemoveAll<ISessionIssuanceGate>();
                services.AddSingleton<ISessionIssuanceGate>(gate);
                var keyProvider = new StaticTestKeyProvider(sessionRsa);
                services.RemoveAll<IBuildZyncSigningKeyProvider>();
                services.AddSingleton<IBuildZyncSigningKeyProvider>(keyProvider);
                services.AddBuildZyncJwtBearerAuthentication(Issuer, keyProvider);
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o => o.RequireHttpsMetadata = false);
                services.PostConfigure<AuthenticationOptions>(o =>
                {
                    o.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                    o.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
                });
                services.RemoveAll<BuildZyncAccessTokenIssuer>();
                services.AddSingleton(new BuildZyncAccessTokenIssuer(Issuer, keyProvider, gate));
            });
        });

        using var client = factory.CreateClient();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<IContractorPasswordHasher>();
            db.Users.AddRange(
                new User
                {
                    Id = "usr_link_owner_1",
                    FullName = "Owner One",
                    Email = "owner1.link@buildzync.lk",
                    Phone = "+94771110011",
                    PasswordHash = hasher.HashPassword("LinkPass123!"),
                    AccountCategory = AccountCategories.ProjectOwner,
                    AccountState = AccountStates.Active,
                    TokenVersion = 1,
                    RegisteredAt = DateTimeOffset.UtcNow
                },
                new User
                {
                    Id = "usr_link_owner_2",
                    FullName = "Owner Two",
                    Email = "owner2.link@buildzync.lk",
                    Phone = "+94771110022",
                    PasswordHash = hasher.HashPassword("LinkPass123!"),
                    AccountCategory = AccountCategories.ProjectOwner,
                    AccountState = AccountStates.Active,
                    TokenVersion = 1,
                    RegisteredAt = DateTimeOffset.UtcNow
                });
            await db.SaveChangesAsync();
        }

        // Sign in Owner 1
        using var signIn1 = await client.PostAsJsonAsync(
            "/v1/auth/sign-in",
            new ContractorSignInRequest("owner1.link@buildzync.lk", "LinkPass123!", "FlutterOwner"));
        Assert.Equal(HttpStatusCode.OK, signIn1.StatusCode);
        var token1 = (await signIn1.Content.ReadFromJsonAsync<MobileOwnerSessionResponse>())!.AccessToken;

        // Wrong step-up password fails 401
        using var badStepUpReq = new HttpRequestMessage(HttpMethod.Post, "/v1/me/linked-identities/google/attempts")
        {
            Content = JsonContent.Create(new GoogleLinkAttemptRequest("FlutterOwner", CurrentPassword: "WrongPassword"))
        };
        badStepUpReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token1);
        using var badStepUpResp = await client.SendAsync(badStepUpReq);
        Assert.Equal(HttpStatusCode.Unauthorized, badStepUpResp.StatusCode);

        // Valid link attempt -> 201
        using var attempt1Req = new HttpRequestMessage(HttpMethod.Post, "/v1/me/linked-identities/google/attempts")
        {
            Content = JsonContent.Create(new GoogleLinkAttemptRequest("FlutterOwner", CurrentPassword: "LinkPass123!"))
        };
        attempt1Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token1);
        using var attempt1Resp = await client.SendAsync(attempt1Req);
        Assert.Equal(HttpStatusCode.Created, attempt1Resp.StatusCode);
        var receipt1 = (await attempt1Resp.Content.ReadFromJsonAsync<GoogleAttemptReceipt>())!;

        var now = DateTimeOffset.UtcNow;
        var idToken1 = GoogleIdTokenFixtureSigner.CreateToken(
            googleRsa,
            "https://accounts.google.com",
            ownerAudience,
            "google-sub-shared-conflict",
            receipt1.Nonce,
            "owner1.gmail@gmail.com",
            now.AddSeconds(-5),
            now.AddMinutes(10));

        using var complete1Req = new HttpRequestMessage(HttpMethod.Post, "/v1/me/linked-identities/google/complete")
        {
            Content = JsonContent.Create(new GoogleLinkCompleteRequest(
                receipt1.AttemptId,
                receipt1.State,
                "FlutterOwner",
                new GoogleProofDto(IdToken: idToken1)))
        };
        complete1Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token1);
        using var complete1Resp = await client.SendAsync(complete1Req);
        Assert.Equal(HttpStatusCode.OK, complete1Resp.StatusCode);
        var linkedDto = (await complete1Resp.Content.ReadFromJsonAsync<LinkedExternalIdentityDto>())!;
        Assert.Equal("google", linkedDto.ProviderCode);
        Assert.Equal("authenticated_link", linkedDto.LinkMethod);
        Assert.Equal("Active", linkedDto.LinkStatus);

        // Sign in Owner 2 and attempt to link the same Google subject -> 409 Conflict
        using var signIn2 = await client.PostAsJsonAsync(
            "/v1/auth/sign-in",
            new ContractorSignInRequest("owner2.link@buildzync.lk", "LinkPass123!", "FlutterOwner"));
        var token2 = (await signIn2.Content.ReadFromJsonAsync<MobileOwnerSessionResponse>())!.AccessToken;

        using var attempt2Req = new HttpRequestMessage(HttpMethod.Post, "/v1/me/linked-identities/google/attempts")
        {
            Content = JsonContent.Create(new GoogleLinkAttemptRequest("FlutterOwner", CurrentPassword: "LinkPass123!"))
        };
        attempt2Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token2);
        using var attempt2Resp = await client.SendAsync(attempt2Req);
        var receipt2 = (await attempt2Resp.Content.ReadFromJsonAsync<GoogleAttemptReceipt>())!;

        var idToken2 = GoogleIdTokenFixtureSigner.CreateToken(
            googleRsa,
            "https://accounts.google.com",
            ownerAudience,
            "google-sub-shared-conflict",
            receipt2.Nonce,
            "owner2.gmail@gmail.com",
            now.AddSeconds(-5),
            now.AddMinutes(10));

        using var complete2Req = new HttpRequestMessage(HttpMethod.Post, "/v1/me/linked-identities/google/complete")
        {
            Content = JsonContent.Create(new GoogleLinkCompleteRequest(
                receipt2.AttemptId,
                receipt2.State,
                "FlutterOwner",
                new GoogleProofDto(IdToken: idToken2)))
        };
        complete2Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token2);
        using var complete2Resp = await client.SendAsync(complete2Req);
        Assert.Equal(HttpStatusCode.Conflict, complete2Resp.StatusCode);
    }
}
