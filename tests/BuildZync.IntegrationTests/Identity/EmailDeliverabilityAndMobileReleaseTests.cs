using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BuildZync.Api.Endpoints.Shared;
using BuildZync.Application.Abstractions;
using BuildZync.Application.Identity.Onboarding;
using BuildZync.Contracts.Modules.Identity;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BuildZync.IntegrationTests;

[Trait("Stakeholder", "Owner")]
[Trait("Stakeholder", "Contractor")]
[Trait("Stakeholder", "Shared")]
public sealed class EmailDeliverabilityAndMobileReleaseTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private sealed class TestHostEnv(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "BuildZync.Api";
        public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class CapturingOtpSink : IOtpNotificationSink
    {
        public int Count { get; private set; }

        public Task DeliverRegistrationOtpAsync(
            string email,
            string fullName,
            string code,
            DateTimeOffset expiresAt,
            CancellationToken cancellationToken = default)
        {
            Count++;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeObjectStorageService : IObjectStorageService
    {
        private readonly Dictionary<string, byte[]> _objects = new(StringComparer.Ordinal);
        public string ProviderName => "FakeR2";
        public bool IsRemotePresign => true;
        public CloudflareR2Options Options { get; } = new() { BucketName = "test-bucket" };

        public Task<PresignedUploadResult> CreatePresignedUploadAsync(PresignedUploadRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<PresignedDownloadResult> CreatePresignedDownloadAsync(PresignedDownloadRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PresignedDownloadResult(
                $"https://r2.example.test/{request.ObjectKey}?sig=test",
                DateTimeOffset.UtcNow.AddMinutes(30),
                ProviderName));

        public Task<StoredObjectVerification> VerifyAndInspectObjectAsync(string objectKey, string expectedMimeType, long maxSizeBytes, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<byte[]?> TryReadBytesAsync(string objectKey, CancellationToken cancellationToken = default) =>
            Task.FromResult(_objects.TryGetValue(objectKey, out var bytes) ? bytes : null);

        public Task PutBytesAsync(string objectKey, byte[] content, string mimeType, CancellationToken cancellationToken = default)
        {
            _objects[objectKey] = content;
            return Task.CompletedTask;
        }

        public Task DeleteObjectAsync(string objectKey, CancellationToken cancellationToken = default)
        {
            _objects.Remove(objectKey);
            return Task.CompletedTask;
        }

        public string CreateSignedLocalToken(string fileAssetId, string operation, DateTimeOffset expiresAtUtc) => "sig";

        public bool ValidateSignedLocalToken(string fileAssetId, string operation, long expiresUnixSeconds, string signatureHex) => true;
    }

    private static DnsAndApiEmailDeliverabilityValidator CreateValidator(
        bool strict = true,
        string? verificationProvider = null,
        string? verificationApiKey = null,
        Func<HttpRequestMessage, HttpResponseMessage>? handler = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["BuildZync:Email:StrictDeliverabilityCheck"] = strict ? "true" : "false",
            ["BuildZync:Email:VerificationProvider"] = verificationProvider,
            ["BuildZync:Email:VerificationApiKey"] = verificationApiKey
        };
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var client = new HttpClient(new StubHttpHandler(handler ?? (_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"Status":0,"Answer":[{"type":15,"data":"5 gmail-smtp-in.l.google.com."}]}""", Encoding.UTF8, "application/json")
        })));
        return new DnsAndApiEmailDeliverabilityValidator(
            cfg,
            new TestHostEnv("Development"),
            NullLogger<DnsAndApiEmailDeliverabilityValidator>.Instance,
            client);
    }

    [Theory]
    [InlineData("user@gamil.com", "gmail.com")]
    [InlineData("user@gmial.com", "gmail.com")]
    [InlineData("user@gmil.com", "gmail.com")]
    [InlineData("user@gmali.com", "gmail.com")]
    public async Task Validator_SuggestsCorrection_ForTypoDomains(string email, string expectedSuggestion)
    {
        var validator = CreateValidator();
        var result = await validator.ValidateAsync(email);

        Assert.False(result.IsDeliverable);
        Assert.Contains(expectedSuggestion, result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("temp@mailinator.com")]
    [InlineData("throw@yopmail.com")]
    [InlineData("fake@tempmail.com")]
    public async Task Validator_RejectsDisposableEmailDomains(string email)
    {
        var validator = CreateValidator();
        var result = await validator.ValidateAsync(email);

        Assert.False(result.IsDeliverable);
        Assert.Contains("Disposable or test", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("ab@gmail.com")]
    [InlineData(".abcde12@gmail.com")]
    [InlineData("user..name@gmail.com")]
    public async Task Validator_EnforcesOfficialGmailUsernameRules(string email)
    {
        var validator = CreateValidator();
        var result = await validator.ValidateAsync(email);

        Assert.False(result.IsDeliverable);
        Assert.Contains("Gmail", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("user@yahoo.com")]
    [InlineData("pm@lankabuild.lk")]
    [InlineData("owner@googlemail.com")]
    [InlineData("staff@outlook.com")]
    public async Task Validator_RejectsNonGmailDomains_WhenGmailOnlyEnforced(string email)
    {
        var validator = CreateValidator();
        var result = await validator.ValidateAsync(email);

        Assert.False(result.IsDeliverable);
        Assert.Contains("@gmail.com", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Validator_RejectsDomainWithMissingMxOrNxdomainFromDnsOverHttps()
    {
        var validator = CreateValidator(handler: _ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"Status":3}""", Encoding.UTF8, "application/json")
        });

        var result = await validator.ValidateAsync("owner.test123@gmail.com");
        Assert.False(result.IsDeliverable);
        Assert.Contains("does not exist", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Validator_RejectsNonExistentGmailMailbox_WhenVerificationApiReportsUndeliverable()
    {
        var validator = CreateValidator(
            verificationProvider: "AbstractApi",
            verificationApiKey: "test-key",
            handler: req =>
            {
                if (req.RequestUri!.Host.Contains("cloudflare-dns.com", StringComparison.OrdinalIgnoreCase))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""{"Status":0,"Answer":[{"type":15,"data":"5 gmail-smtp-in.l.google.com."}]}""", Encoding.UTF8, "application/json")
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"deliverability":"UNDELIVERABLE","is_smtp_valid":{"value":false}}""", Encoding.UTF8, "application/json")
                };
            });

        var result = await validator.ValidateAsync("fake99999nonexistent@gmail.com");
        Assert.False(result.IsDeliverable);
        Assert.Contains("does not exist", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task BothOwnerAndContractorRegistration_RejectUndeliverableEmail_BeforePersistingOrSendingOtp()
    {
        var dbName = $"bz_email_gate_{Guid.NewGuid():N}";
        await using var db = new BuildZyncDbContext(
            new DbContextOptionsBuilder<BuildZyncDbContext>().UseInMemoryDatabase(dbName).Options);
        var workspace = new EfContractorRegistrationWorkspace(db);
        var hasher = new Pbkdf2ContractorPasswordHasher();
        var otpSink = new CapturingOtpSink();
        var validator = CreateValidator(handler: _ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"Status":3}""", Encoding.UTF8, "application/json")
        });

        var service = new ContractorRegistrationService(workspace, hasher, otpSink, validator);

        var ownerRes = await service.RegisterOwnerAsync(new OwnerRegisterCommand(
            FullName: "Test Owner",
            Email: "owner@gamil.com",
            Password: "Password123!",
            Phone: "+94771234567",
            District: "Colombo",
            PreferredLanguage: "en",
            Now: DateTimeOffset.UtcNow));

        var pmRes = await service.RegisterAsync(new ContractorRegisterCommand(
            FullName: "Test PM",
            Email: "pm@mailinator.com",
            Phone: "+94771234568",
            LegalName: "Test Builders Ltd",
            District: "Colombo",
            Password: "Password123!",
            TradingName: "Test Builders",
            BusinessRegNo: "PV-88811",
            CidaGrade: "C2",
            HeadOfficeAddress: "Colombo",
            Now: DateTimeOffset.UtcNow));

        Assert.False(ownerRes.Success);
        Assert.Equal(ContractorRegistrationRejection.InvalidInput, ownerRes.Rejection);
        Assert.False(pmRes.Success);
        Assert.Equal(ContractorRegistrationRejection.InvalidInput, pmRes.Rejection);
        Assert.Equal(0, otpSink.Count);
        Assert.Empty(await db.Users.ToListAsync());
    }

    [Fact]
    public async Task MobileReleaseEndpoint_And_BrevoWebhookEndpoint_WorkEndToEnd()
    {
        var dbName = $"bz_mobile_rel_{Guid.NewGuid():N}";
        var storage = new FakeObjectStorageService();

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnectionString);
            builder.UseSetting("BuildZync:Email:BrevoWebhookToken", "whsec_test_123");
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
                services.RemoveAll<IObjectStorageService>();
                services.AddSingleton<IObjectStorageService>(storage);
            });
        });

        using var client = factory.CreateClient();

        // 1. Before any manifest exists -> available = false
        var emptyResp = await client.GetFromJsonAsync<JsonElement>("/v1/public/mobile-release/android");
        Assert.False(emptyResp.GetProperty("available").GetBoolean());

        // 2. Store manifest -> available = true with presigned downloadUrl
        var manifestJson = JsonSerializer.SerializeToUtf8Bytes(new AndroidReleaseManifest(
            VersionCode: 2,
            VersionName: "1.0.1",
            ApkObjectKey: "releases/android/buildzync-owner-v1.0.1-b2.apk",
            ApkFileName: "buildzync-owner-v1.0.1-b2.apk",
            ApkSizeBytes: 70_000_000,
            Sha256: "abc123",
            ReleaseNotes: "Online updater enabled",
            Mandatory: false,
            PublishedAtUtc: DateTimeOffset.UtcNow));
        await storage.PutBytesAsync(MobileReleaseAndWebhookEndpoints.AndroidLatestManifestKey, manifestJson, "application/json");

        var liveResp = await client.GetFromJsonAsync<JsonElement>("/v1/public/mobile-release/android");
        Assert.True(liveResp.GetProperty("available").GetBoolean());
        Assert.Equal(2, liveResp.GetProperty("versionCode").GetInt32());
        Assert.Equal("1.0.1", liveResp.GetProperty("versionName").GetString());
        Assert.StartsWith("https://r2.example.test/releases/android/", liveResp.GetProperty("downloadUrl").GetString());

        // 3. Seed pending user + OTP challenge, then send Brevo hard_bounce webhook
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            db.Users.Add(new User
            {
                Id = "usr_bounce_1",
                FullName = "Bounce User",
                Email = "bounced999@gmail.com",
                Phone = "+94770000001",
                AccountCategory = AccountCategories.ProjectOwner,
                AccountState = AccountStates.Pending,
                RegisteredAt = DateTimeOffset.UtcNow
            });
            db.Set<AuthChallenge>().Add(new AuthChallenge
            {
                Id = "chl_bounce_1",
                UserId = "usr_bounce_1",
                Purpose = ContractorRegistrationService.RegistrationOtpPurpose,
                SecretHash = "hash",
                AttemptCount = 0,
                ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(10),
                CreatedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }

        // Wrong token rejected
        var unauthorized = await client.PostAsJsonAsync("/v1/webhooks/brevo?token=wrong", new { @event = "hard_bounce", email = "bounced999@gmail.com" });
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);

        // Valid token invalidates pending account + consumes OTP challenge
        var webhookResp = await client.PostAsJsonAsync(
            "/v1/webhooks/brevo?token=whsec_test_123",
            new { @event = "hard_bounce", email = "bounced999@gmail.com", reason = "550 5.1.1 User Unknown" });
        webhookResp.EnsureSuccessStatusCode();
        var body = await webhookResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, body.GetProperty("processed").GetInt32());

        using (var verifyScope = factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var user = await db.Users.SingleAsync(u => u.Id == "usr_bounce_1");
            var challenge = await db.Set<AuthChallenge>().SingleAsync(c => c.Id == "chl_bounce_1");
            Assert.Equal(AccountStates.Deactivated, user.AccountState);
            Assert.NotNull(challenge.ConsumedAt);
        }
    }
}
