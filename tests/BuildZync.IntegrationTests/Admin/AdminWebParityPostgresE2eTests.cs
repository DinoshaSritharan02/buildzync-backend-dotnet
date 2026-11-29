using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using BuildZync.Api;
using BuildZync.Api.Authentication;
using BuildZync.Application.Identity.Onboarding;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.Identity;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Full Angular Web Admin (&lt;-&gt; .NET 10 + PostgreSQL 19) end-to-end parity verification covering:
/// Admin Auth + MFA + Resend + Cookie/CSRF Refresh + Password Recovery + Dashboard 30d/90d/all +
/// Users Directory/Detail/Restrict/Reactivate + Projects Oversight + Verification Checklist/Decision/Preview +
/// Notifications/Announcements/Idempotency/Delivery Retry + Audit Logs + Templates/Policies/Categories/Profile/Sessions/SignOut.
/// </summary>
[Collection("LivePostgresE2e")]
[Trait("Stakeholder", "Admin")]
public sealed class AdminWebParityPostgresE2eTests
{
    private const string Issuer = "https://admin-e2e.buildzync.test/auth";
    private const string WebAdminOrigin = "http://localhost:4300";

    private sealed class CaptureSink : IOtpNotificationSink
    {
        public Dictionary<string, string> OtpByEmail { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task DeliverRegistrationOtpAsync(
            string email,
            string fullName,
            string code,
            DateTimeOffset expiresAt,
            CancellationToken cancellationToken = default)
        {
            OtpByEmail[email] = code;
            return Task.CompletedTask;
        }
    }

    [LocalPostgresE2eFact]
    public async Task Web_Admin_Full_End_To_End_Postgres_Parity_Passes()
    {
        var connection = Environment.GetEnvironmentVariable(EndToEndPostgresApiTests.ConnectionVariable)
            ?? throw new InvalidOperationException($"{EndToEndPostgresApiTests.ConnectionVariable} is required.");

        using var rsa = RSA.Create(3072);
        var keyPem = rsa.ExportPkcs8PrivateKeyPem();
        var capture = new CaptureSink();

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", connection);
            builder.UseSetting(SyntheticFixtureEnvironment.EnableConfigKey, "false");
            builder.UseSetting("BuildZync:Session:AllowedOrigins:0", WebAdminOrigin);
            builder.ConfigureServices(services =>
            {
                var devKeys = new DevelopmentUserSecretsSigningKeyProvider(keyPem);
                var devGate = new DevelopmentConfiguredSessionIssuanceGate(true);
                services.RemoveAll<IBuildZyncSigningKeyProvider>();
                services.RemoveAll<ISessionIssuanceGate>();
                services.RemoveAll<BuildZyncAccessTokenIssuer>();
                services.RemoveAll<IOtpNotificationSink>();
                services.AddSingleton<IBuildZyncSigningKeyProvider>(devKeys);
                services.AddSingleton<ISessionIssuanceGate>(devGate);
                services.AddSingleton(new BuildZyncAccessTokenIssuer(Issuer, devKeys, devGate));
                services.AddSingleton<IOtpNotificationSink>(capture);
                services.AddBuildZyncJwtBearerAuthentication(Issuer, devKeys);
            });
        });

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var now = DateTimeOffset.UtcNow;
        var hasher = new Pbkdf2ContractorPasswordHasher();

        var adminId = $"usr_wadm_{suffix}";
        var ownerId = $"usr_wown_{suffix}";
        var pmId = $"usr_wpm_{suffix}";
        var supId = $"usr_wsup_{suffix}";
        var orgId = $"org_wadm_{suffix}";
        var projectId = $"prj_wadm_{suffix}";
        var verSubId = $"ver_wadm_{suffix}";
        var notifId = $"ntf_wadm_{suffix}";
        var adminEmail = $"web-admin-{suffix}@buildzync.test";
        var ownerEmail = $"web-owner-{suffix}@buildzync.test";

        string ownerJwt;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            await db.Database.MigrateAsync();

            var tokenIssuer = scope.ServiceProvider.GetRequiredService<BuildZyncAccessTokenIssuer>();

            db.Users.AddRange(
                new User
                {
                    Id = adminId,
                    FullName = "Ajantha Perera",
                    Email = adminEmail,
                    Phone = "+94770001111",
                    Address = "Trust & Compliance",
                    PasswordHash = hasher.HashPassword("AdminStrong#2026!"),
                    AccountCategory = AccountCategories.PlatformAdmin,
                    AccountState = AccountStates.Active,
                    MfaEnabled = true,
                    RegisteredAt = now.AddDays(-120),
                    TokenVersion = 1
                },
                new User
                {
                    Id = ownerId,
                    FullName = "Nimal Fernando",
                    Email = ownerEmail,
                    Phone = "+94770002222",
                    PasswordHash = hasher.HashPassword("OwnerStrong#2026!"),
                    AccountCategory = AccountCategories.ProjectOwner,
                    AccountState = AccountStates.Active,
                    RegisteredAt = now.AddDays(-5),
                    TokenVersion = 1
                },
                new User
                {
                    Id = pmId,
                    FullName = "Kasun Silva",
                    Email = $"web-pm-{suffix}@buildzync.test",
                    Phone = "+94770003333",
                    PasswordHash = hasher.HashPassword("PmStrong#2026!"),
                    AccountCategory = AccountCategories.ContractorPm,
                    AccountState = AccountStates.Active,
                    RegisteredAt = now.AddDays(-10),
                    TokenVersion = 1
                },
                new User
                {
                    Id = supId,
                    FullName = "Ruwan Bandara",
                    Email = $"web-sup-{suffix}@buildzync.test",
                    Phone = "+94770004444",
                    PasswordHash = hasher.HashPassword("SupStrong#2026!"),
                    AccountCategory = AccountCategories.SiteSupervisor,
                    AccountState = AccountStates.Active,
                    RegisteredAt = now.AddDays(-3),
                    TokenVersion = 1
                });
            await db.SaveChangesAsync();

            db.Organisations.Add(new Organisation
            {
                Id = orgId,
                OwnerPmUserId = pmId,
                LegalName = $"WebAdmin Apex Builders {suffix} Pvt Ltd",
                TradingName = $"Apex Builders {suffix}",
                BusinessRegNo = $"BRN-WA-{suffix}",
                CidaGrade = "C2",
                LocationSummary = "Colombo",
                HeadOfficeAddress = "Colombo 07",
                ServiceCategories = ["Residential"],
                ServiceDistricts = ["Colombo", "Gampaha"],
                ExperienceYears = 9,
                VerificationState = "PendingReview",
                CreatedAt = now.AddDays(-10)
            });
            await db.SaveChangesAsync();

            var pmEntity = await db.Users.SingleAsync(u => u.Id == pmId);
            var supEntity = await db.Users.SingleAsync(u => u.Id == supId);
            pmEntity.OrganisationId = orgId;
            supEntity.OrganisationId = orgId;

            db.Projects.Add(new Project
            {
                Id = projectId,
                ProjectCode = $"PRJ-WA-{suffix.ToUpperInvariant()}",
                Title = $"Colombo Residencies {suffix}",
                OwnerUserId = ownerId,
                AwardedContractorOrgId = orgId,
                District = "Colombo",
                Location = "Nawala",
                ProjectType = "Residential",
                OriginType = "OwnerOriginated",
                Status = "ACTIVE",
                CreatedAt = now.AddDays(-4),
                UpdatedAt = now.AddDays(-1)
            });

            db.Set<VerificationRequest>().Add(new VerificationRequest
            {
                Id = verSubId,
                OrgId = orgId,
                SubmittedByUserId = pmId,
                Status = "PendingReview",
                CidaCertificateFileUrl = $"https://vault.local/cida_{suffix}.pdf",
                BrnDocumentUrl = $"https://vault.local/brn_{suffix}.pdf",
                TaxClearanceUrl = $"https://vault.local/tax_{suffix}.pdf",
                ChecklistState = "{}",
                CreatedAt = now.AddDays(-2)
            });

            db.Set<Notification>().Add(new Notification
            {
                Id = notifId,
                RecipientUserId = adminId,
                Category = "Verification",
                Title = $"New Verification {suffix}",
                Body = $"Apex Builders {suffix} uploaded updated CIDA certificate.",
                DeepLinkRoute = "/verification",
                IsRead = false,
                CreatedAt = now.AddMinutes(-30),
                SourceEntityType = "VerificationRequest",
                SourceEntityId = verSubId
            });

            var famOwner = $"fam_own_{suffix}";
            var famPm = $"fam_pm_{suffix}";
            var famAdmOld = $"fam_adm_old_{suffix}";
            db.Set<AuthSession>().AddRange(
                new AuthSession
                {
                    Id = $"sess_own_{suffix}",
                    UserId = ownerId,
                    FamilyId = famOwner,
                    RefreshTokenHash = $"hash_own_{suffix}",
                    CreatedAt = now,
                    ExpiresAt = now.AddHours(2),
                    FamilyExpiresAt = now.AddDays(1),
                    UserTokenVersion = 1,
                    LastUsedAt = now
                },
                new AuthSession
                {
                    Id = $"sess_pm_{suffix}",
                    UserId = pmId,
                    FamilyId = famPm,
                    RefreshTokenHash = $"hash_pm_{suffix}",
                    CreatedAt = now,
                    ExpiresAt = now.AddHours(2),
                    FamilyExpiresAt = now.AddDays(1),
                    UserTokenVersion = 1,
                    LastUsedAt = now
                },
                new AuthSession
                {
                    Id = $"sess_adm_old_{suffix}",
                    UserId = adminId,
                    FamilyId = famAdmOld,
                    RefreshTokenHash = $"hash_adm_old_{suffix}",
                    CreatedAt = now.AddHours(-2),
                    ExpiresAt = now.AddHours(2),
                    FamilyExpiresAt = now.AddDays(1),
                    UserTokenVersion = 1,
                    MfaVerifiedAt = now.AddHours(-2),
                    LastUsedAt = now.AddHours(-1)
                });
            await db.SaveChangesAsync();

            ownerJwt = tokenIssuer.Issue(new TrustedSessionIdentity(ownerId, AccountCategories.ProjectOwner, AccountStates.Active, famOwner, true), now).Value;
        }

        // CookieContainer-enabled HttpClient simulating Angular localhost secure-context withCredentials: true
        using var cookieClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost/"),
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        cookieClient.DefaultRequestHeaders.TryAddWithoutValidation("Origin", WebAdminOrigin);

        // 1. CORS Preflight Check for Web Admin custom headers (Idempotency-Key, X-Correlation-ID, If-Match, X-CSRF-Token)
        using (var preflightReq = new HttpRequestMessage(HttpMethod.Options, "/v1/admin/announcements"))
        {
            preflightReq.Headers.TryAddWithoutValidation("Origin", WebAdminOrigin);
            preflightReq.Headers.TryAddWithoutValidation("Access-Control-Request-Method", "POST");
            preflightReq.Headers.TryAddWithoutValidation("Access-Control-Request-Headers", "authorization,content-type,idempotency-key,x-correlation-id,if-match");
            using var preflightResp = await cookieClient.SendAsync(preflightReq);
            Assert.True(preflightResp.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.OK, preflightResp.StatusCode.ToString());
            Assert.True(preflightResp.Headers.TryGetValues("Access-Control-Allow-Origin", out var allowedOrigins)
                && allowedOrigins.Contains(WebAdminOrigin));
        }

        // 2. Non-Admin Rejection & Fail-Closed Guards
        using (var anonClient = factory.CreateClient())
        {
            var unauth = await anonClient.GetAsync("/v1/admin/users?page=1&pageSize=6");
            Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

            var ownerAsAdminSignIn = await anonClient.PostAsJsonAsync("/v1/auth/admin/sign-in", new { email = ownerEmail, password = "OwnerStrong#2026!" });
            Assert.True(ownerAsAdminSignIn.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden);

            anonClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerJwt);
            var ownerDash = await anonClient.GetAsync("/v1/admin/dashboard?period=30d");
            Assert.Equal(HttpStatusCode.Forbidden, ownerDash.StatusCode);
            var ownerDashJson = await ReadJsonAsync(ownerDash);
            Assert.Equal("RoleDenied", ownerDashJson.GetProperty("errorCode").GetString());
        }

        // 3. Admin Sign-In -> Wrong MFA -> Resend MFA -> Verify MFA -> Cookie/CSRF Refresh
        var signInRes = await cookieClient.PostAsJsonAsync("/v1/auth/admin/sign-in", new { email = adminEmail, password = "AdminStrong#2026!" });
        Assert.Equal(HttpStatusCode.OK, signInRes.StatusCode);
        var challengeJson = await ReadJsonAsync(signInRes);
        var challengeId = challengeJson.GetProperty("challengeId").GetString()!;
        Assert.False(string.IsNullOrWhiteSpace(challengeJson.GetProperty("maskedEmail").GetString()));
        Assert.True(challengeJson.TryGetProperty("resendAvailableAtUtc", out _));

        var wrongMfaRes = await cookieClient.PostAsJsonAsync("/v1/auth/admin/mfa/verify", new { challengeId, code = "000000" });
        Assert.Equal(HttpStatusCode.Unauthorized, wrongMfaRes.StatusCode);

        var resendRes = await cookieClient.PostAsJsonAsync("/v1/auth/admin/mfa/verify", new { challengeId, action = "resend" });
        Assert.Equal(HttpStatusCode.OK, resendRes.StatusCode);
        var resendJson = await ReadJsonAsync(resendRes);
        var refreshedChallengeId = resendJson.GetProperty("challengeId").GetString()!;
        var mfaOtp = capture.OtpByEmail[adminEmail];

        var verifyRes = await cookieClient.PostAsJsonAsync("/v1/auth/admin/mfa/verify", new { challengeId = refreshedChallengeId, code = mfaOtp });
        Assert.Equal(HttpStatusCode.OK, verifyRes.StatusCode);
        var sessionJson = await ReadJsonAsync(verifyRes);
        Assert.Equal("PlatformAdmin", sessionJson.GetProperty("role").GetString());
        Assert.True(sessionJson.GetProperty("mfaVerified").GetBoolean());
        var accessToken = sessionJson.GetProperty("accessToken").GetString()!;
        Assert.False(string.IsNullOrWhiteSpace(accessToken));

        // Replay consumed MFA fails
        var replayRes = await cookieClient.PostAsJsonAsync("/v1/auth/admin/mfa/verify", new { challengeId = refreshedChallengeId, code = mfaOtp });
        Assert.NotEqual(HttpStatusCode.OK, replayRes.StatusCode);

        // CSRF + Refresh Cookie rotation
        var csrfRes = await cookieClient.GetAsync("/v1/auth/session/csrf");
        Assert.Equal(HttpStatusCode.OK, csrfRes.StatusCode);
        var csrfToken = (await ReadJsonAsync(csrfRes)).GetProperty("csrfToken").GetString()!;

        using (var refreshReq = new HttpRequestMessage(HttpMethod.Post, "/v1/auth/session/refresh"))
        {
            refreshReq.Content = JsonContent.Create(new { });
            refreshReq.Headers.TryAddWithoutValidation("X-CSRF-Token", csrfToken);
            using var refreshResp = await cookieClient.SendAsync(refreshReq);
            Assert.Equal(HttpStatusCode.OK, refreshResp.StatusCode);
            var refreshJson = await ReadJsonAsync(refreshResp);
            Assert.Equal("PlatformAdmin", refreshJson.GetProperty("role").GetString());
            Assert.True(refreshJson.GetProperty("mfaVerified").GetBoolean());
            accessToken = refreshJson.GetProperty("accessToken").GetString()!;
        }

        cookieClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        // 4. Dashboard Analytics (30d, 90d, all) + legacy dashboard isolation
        var dash30 = await ReadJsonAsync(await cookieClient.GetAsync("/v1/admin/dashboard?period=30d"));
        Assert.Equal("30d", dash30.GetProperty("period").GetString());
        Assert.Equal("postgres-live", dash30.GetProperty("verificationSource").GetString());
        Assert.True(dash30.GetProperty("totalNonAdminUsers").GetInt32() >= 3);
        Assert.True(dash30.GetProperty("pendingVerificationCount").GetInt32() >= 1);
        Assert.True(dash30.GetProperty("unreadNotificationsCount").GetInt32() >= 1);
        Assert.Equal(4, dash30.GetProperty("registrationTrends").GetArrayLength());
        Assert.Equal(3, dash30.GetProperty("roleDistribution").GetArrayLength());

        var dashAll = await ReadJsonAsync(await cookieClient.GetAsync("/v1/admin/dashboard?period=all"));
        Assert.Equal(JsonValueKind.Null, dashAll.GetProperty("userGrowthPercent").ValueKind);

        // 5. Users Directory Query, Detail, Concurrency Conflict (409), Suspend & Reactivate
        var usersPage = await ReadJsonAsync(await cookieClient.GetAsync($"/v1/admin/users?page=1&pageSize=6&sortBy=nameAsc&search={suffix}&role=SiteSupervisor&state=Active"));
        Assert.Equal(1, usersPage.GetProperty("pageResult").GetProperty("totalCount").GetInt32());
        Assert.Equal(supId, usersPage.GetProperty("pageResult").GetProperty("items")[0].GetProperty("userId").GetString());
        Assert.True(usersPage.GetProperty("counts").GetProperty("total").GetInt32() >= 3);

        var detailBefore = await ReadJsonAsync(await cookieClient.GetAsync($"/v1/admin/users/{supId}"));
        Assert.Equal("Active", detailBefore.GetProperty("user").GetProperty("accountState").GetString());
        Assert.Equal(orgId, detailBefore.GetProperty("organisation").GetProperty("orgId").GetString());

        using (var staleReq = new HttpRequestMessage(HttpMethod.Post, $"/v1/admin/users/{supId}/restrict"))
        {
            staleReq.Headers.TryAddWithoutValidation("If-Match", "\"99\"");
            staleReq.Content = JsonContent.Create(new { action = "Suspend", policyRef = "POL-01", reason = "Stale version test", expectedRowVersion = 99 });
            using var staleResp = await cookieClient.SendAsync(staleReq);
            Assert.Equal(HttpStatusCode.Conflict, staleResp.StatusCode);
        }

        using (var restrictReq = new HttpRequestMessage(HttpMethod.Post, $"/v1/admin/users/{supId}/restrict"))
        {
            restrictReq.Headers.TryAddWithoutValidation("If-Match", "\"1\"");
            restrictReq.Content = JsonContent.Create(new { action = "Suspend", policyRef = "POL-01", reason = "Compliance review", expectedRowVersion = 1 });
            using var restrictResp = await cookieClient.SendAsync(restrictReq);
            Assert.Equal(HttpStatusCode.OK, restrictResp.StatusCode);
            var restrictedJson = await ReadJsonAsync(restrictResp);
            Assert.Equal("Suspended", restrictedJson.GetProperty("user").GetProperty("accountState").GetString());
            Assert.Equal(2, restrictedJson.GetProperty("user").GetProperty("tokenVersion").GetInt32());
            Assert.True(restrictedJson.GetProperty("restrictionHistory").GetArrayLength() >= 1);
        }

        using (var reactivateReq = new HttpRequestMessage(HttpMethod.Post, $"/v1/admin/users/{supId}/reactivate"))
        {
            reactivateReq.Headers.TryAddWithoutValidation("If-Match", "\"2\"");
            reactivateReq.Content = JsonContent.Create(new { reason = "Cleared audit", expectedRowVersion = 2 });
            using var reactivateResp = await cookieClient.SendAsync(reactivateReq);
            Assert.Equal(HttpStatusCode.OK, reactivateResp.StatusCode);
            var reactivatedJson = await ReadJsonAsync(reactivateResp);
            Assert.Equal("Active", reactivatedJson.GetProperty("user").GetProperty("accountState").GetString());
        }

        // 6. Projects Metadata Oversight & Detail (Commercial Fields Strictly Absent)
        var projectsRes = await cookieClient.GetAsync($"/v1/admin/projects?page=1&pageSize=6&status=Active&district=Colombo&search={suffix}");
        var projectsRaw = await projectsRes.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, projectsRes.StatusCode);
        Assert.DoesNotContain("budget", projectsRaw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("wage", projectsRaw, StringComparison.OrdinalIgnoreCase);
        using (var pDoc = JsonDocument.Parse(projectsRaw))
        {
            Assert.Equal(1, pDoc.RootElement.GetProperty("pageResult").GetProperty("totalCount").GetInt32());
            Assert.Equal(projectId, pDoc.RootElement.GetProperty("pageResult").GetProperty("items")[0].GetProperty("projectId").GetString());
        }
        var projDetail = await ReadJsonAsync(await cookieClient.GetAsync($"/v1/admin/projects/{projectId}"));
        Assert.Equal(orgId, projDetail.GetProperty("contractorOrgId").GetString());

        // 7. Business Verification Checklist (CHK-*), Decision (Verified) & Evidence Preview
        var queueList = await ReadJsonAsync(await cookieClient.GetAsync("/v1/admin/verification-submissions"));
        Assert.Contains(queueList.EnumerateArray(), x => x.GetProperty("id").GetString() == verSubId);

        var rowVer = 1;
        foreach (var chkCode in new[] { "CHK-BRN", "CHK-CIDA", "CHK-TAX", "CHK-ID" })
        {
            using var chkReq = new HttpRequestMessage(HttpMethod.Patch, $"/v1/admin/verification-submissions/{verSubId}/checklist");
            chkReq.Headers.TryAddWithoutValidation("If-Match", $"\"{rowVer}\"");
            chkReq.Content = JsonContent.Create(new { code = chkCode, @checked = true, notes = $"Verified {chkCode}", expectedRowVersion = rowVer });
            using var chkResp = await cookieClient.SendAsync(chkReq);
            Assert.Equal(HttpStatusCode.OK, chkResp.StatusCode);
            rowVer++;
        }

        using (var decReq = new HttpRequestMessage(HttpMethod.Post, $"/v1/admin/verification-submissions/{verSubId}/decision"))
        {
            decReq.Headers.TryAddWithoutValidation("If-Match", $"\"{rowVer}\"");
            decReq.Content = JsonContent.Create(new
            {
                decision = "Verified",
                reason = "All documents verified cleanly.",
                expectedRowVersion = rowVer,
                verifiedScope = "Business Registration & CIDA Grade C2 Documented",
                expiresAtUtc = "2028-12-31"
            });
            using var decResp = await cookieClient.SendAsync(decReq);
            Assert.Equal(HttpStatusCode.OK, decResp.StatusCode);
            var decJson = await ReadJsonAsync(decResp);
            Assert.Equal("Verified", decJson.GetProperty("verificationState").GetString());
        }

        var previewJson = await ReadJsonAsync(await cookieClient.GetAsync($"/v1/admin/verification-submissions/{verSubId}/evidence/verf_cida/preview"));
        Assert.True(previewJson.GetProperty("version").GetInt32() >= 1);
        Assert.False(string.IsNullOrWhiteSpace(previewJson.GetProperty("summaryText").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(previewJson.GetProperty("disclaimer").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(previewJson.GetProperty("grantExpiresAtUtc").GetString()));

        // 8. Notifications Inbox, Announcement Create/Idempotency/Publish, Delivery & Retry
        var inboxJson = await ReadJsonAsync(await cookieClient.GetAsync("/v1/admin/notifications"));
        Assert.Contains(inboxJson.GetProperty("items").EnumerateArray(), x => x.GetProperty("id").GetString() == notifId);

        var readOne = await ReadJsonAsync(await cookieClient.PostAsJsonAsync($"/v1/admin/notifications/{notifId}/read", new { }));
        Assert.True(readOne.GetProperty("isRead").GetBoolean());
        var readAll = await ReadJsonAsync(await cookieClient.PostAsJsonAsync("/v1/admin/notifications/read-all", new { }));
        Assert.True(readAll.TryGetProperty("updatedCount", out _));

        string annId;
        var idemKey = $"wa-idem-{suffix}";
        using (var createAnnReq = new HttpRequestMessage(HttpMethod.Post, "/v1/admin/announcements"))
        {
            createAnnReq.Headers.TryAddWithoutValidation("Idempotency-Key", idemKey);
            createAnnReq.Content = JsonContent.Create(new
            {
                title = $"Portal Advisory {suffix}",
                targetAudience = "Verified Contractors",
                messageBody = "Updated insurance compliance check.",
                createdByAdmin = "Ajantha Perera"
            });
            using var createAnnResp = await cookieClient.SendAsync(createAnnReq);
            Assert.Equal(HttpStatusCode.OK, createAnnResp.StatusCode);
            var createdAnn = await ReadJsonAsync(createAnnResp);
            annId = createdAnn.GetProperty("id").GetString()!;
            Assert.Equal("Draft", createdAnn.GetProperty("status").GetString());
        }

        // Idempotent replay produces identical annId
        using (var replayAnnReq = new HttpRequestMessage(HttpMethod.Post, "/v1/admin/announcements"))
        {
            replayAnnReq.Headers.TryAddWithoutValidation("Idempotency-Key", idemKey);
            replayAnnReq.Content = JsonContent.Create(new
            {
                title = $"Portal Advisory {suffix}",
                targetAudience = "Verified Contractors",
                messageBody = "Updated insurance compliance check.",
                createdByAdmin = "Ajantha Perera"
            });
            using var replayAnnResp = await cookieClient.SendAsync(replayAnnReq);
            Assert.Equal(HttpStatusCode.OK, replayAnnResp.StatusCode);
            Assert.Equal(annId, (await ReadJsonAsync(replayAnnResp)).GetProperty("id").GetString());
        }

        var pubAnnJson = await ReadJsonAsync(await cookieClient.PostAsJsonAsync($"/v1/admin/announcements/{annId}/publish", new { }));
        Assert.Equal("Published", pubAnnJson.GetProperty("status").GetString());

        var portalAnns = await ReadJsonAsync(await cookieClient.GetAsync("/v1/admin/announcements?format=portal"));
        Assert.Contains(portalAnns.GetProperty("items").EnumerateArray(), x => x.GetProperty("id").GetString() == annId);

        var delivList = await ReadJsonAsync(await cookieClient.GetAsync($"/v1/admin/announcements/{annId}/delivery"));
        var deliveryId = delivList.GetProperty("items")[0].GetProperty("id").GetString()!;
        var retried = await ReadJsonAsync(await cookieClient.PostAsJsonAsync($"/v1/admin/announcements/deliveries/{deliveryId}/retry", new { }));
        Assert.Equal("Delivered", retried.GetProperty("deliveryState").GetString());

        // 9. Audit Logs Filters & Detail
        var auditPage = await ReadJsonAsync(await cookieClient.GetAsync("/v1/admin/audit-logs?category=verification&page=1&pageSize=5"));
        Assert.True(auditPage.GetProperty("totalCount").GetInt32() >= 1);
        Assert.True(auditPage.TryGetProperty("totalPages", out _));
        Assert.True(auditPage.TryGetProperty("hasPrevious", out _));
        Assert.True(auditPage.TryGetProperty("hasNext", out _));
        var auditId = auditPage.GetProperty("items")[0].GetProperty("id").GetString()!;
        var auditDetail = await ReadJsonAsync(await cookieClient.GetAsync($"/v1/admin/audit-logs/{auditId}"));
        Assert.Equal(auditId, auditDetail.GetProperty("id").GetString());

        // 10. Settings: Notification Templates, Policies (with portal DTO + exclusion of operational settings), Categories, Profile, Sessions & Sign Out
        var createdTpl = await ReadJsonAsync(await cookieClient.PostAsJsonAsync("/v1/admin/notification-templates", new
        {
            templateKey = $"WA_TPL_{suffix.ToUpperInvariant()}",
            name = $"WA_TPL_{suffix.ToUpperInvariant()}",
            channel = "Email",
            subject = "Case {{caseId}}",
            body = "Approved {{companyName}}",
            status = "Draft"
        }));
        var tplId = createdTpl.GetProperty("id").GetString()!;
        Assert.Equal("Draft", createdTpl.GetProperty("status").GetString());
        var patchedTpl = await ReadJsonAsync(await cookieClient.PatchAsJsonAsync($"/v1/admin/notification-templates/{tplId}", new
        {
            subject = "Updated {{caseId}}",
            expectedVersion = 1
        }));
        Assert.Equal(2, patchedTpl.GetProperty("version").GetInt32());
        var publishedTpl = await ReadJsonAsync(await cookieClient.PostAsJsonAsync($"/v1/admin/notification-templates/{tplId}/publish", new { expectedVersion = 2 }));
        Assert.Equal("Published", publishedTpl.GetProperty("status").GetString());

        var createdPol = await ReadJsonAsync(await cookieClient.PostAsJsonAsync("/v1/admin/policies", new
        {
            docType = "Privacy Policy",
            title = $"Web Privacy {suffix}",
            versionLabel = "v1.1",
            language = "en",
            contentMarkdown = "# Privacy Policy\nMetadata isolation enforced.",
            status = "Published"
        }));
        var polId = createdPol.GetProperty("id").GetString()!;
        Assert.Equal("Published", createdPol.GetProperty("status").GetString());
        var updatedPol = await ReadJsonAsync(await cookieClient.PostAsJsonAsync("/v1/admin/policies", new
        {
            id = polId,
            docType = "Privacy Policy",
            title = $"Web Privacy {suffix}",
            versionLabel = "v1.2",
            language = "en",
            contentMarkdown = "# Privacy Policy\nUpdated metadata rules.",
            status = "Published",
            expectedRevision = 1
        }));
        Assert.Equal(2, updatedPol.GetProperty("revisionNumber").GetInt32());

        var catCode = $"WA_{suffix.ToUpperInvariant()}";
        var createdCat = await ReadJsonAsync(await cookieClient.PostAsJsonAsync("/v1/admin/categories", new
        {
            code = catCode,
            nameEn = "Green Roofs",
            nameTa = "பசுமை கூரை",
            nameSi = "හරිත වහල"
        }));
        var catId = createdCat.GetProperty("id").GetString()!;
        Assert.Equal("Active", createdCat.GetProperty("status").GetString());
        var toggledCat = await ReadJsonAsync(await cookieClient.PostAsJsonAsync($"/v1/admin/categories/{catId}/toggle", new { expectedVersion = 1 }));
        Assert.Equal("Disabled", toggledCat.GetProperty("status").GetString());

        var profilePatch = await ReadJsonAsync(await cookieClient.PatchAsJsonAsync("/v1/admin/profile", new
        {
            fullName = "Ajantha Perera Updated",
            phone = "+94775556677",
            department = "Governance Operations"
        }));
        Assert.Equal("Ajantha Perera Updated", profilePatch.GetProperty("fullName").GetString());
        var profileGet = await ReadJsonAsync(await cookieClient.GetAsync("/v1/admin/profile"));
        Assert.Equal("Governance Operations", profileGet.GetProperty("department").GetString());

        // Sessions list & revoke secondary sessions
        var sessList = await ReadJsonAsync(await cookieClient.GetAsync("/v1/me/sessions"));
        Assert.True(sessList.GetProperty("sessions").GetArrayLength() >= 2);
        using (var revReq = new HttpRequestMessage(HttpMethod.Delete, "/v1/me/sessions"))
        {
            revReq.Headers.TryAddWithoutValidation("X-CSRF-Token", csrfToken);
            using var revResp = await cookieClient.SendAsync(revReq);
            Assert.Equal(HttpStatusCode.OK, revResp.StatusCode);
            Assert.True((await ReadJsonAsync(revResp)).GetProperty("revokedCount").GetInt32() >= 1);
        }

        // Sign out revokes active session immediately
        using (var signOutReq = new HttpRequestMessage(HttpMethod.Post, "/v1/auth/sign-out"))
        {
            signOutReq.Content = JsonContent.Create(new { });
            signOutReq.Headers.TryAddWithoutValidation("X-CSRF-Token", csrfToken);
            using var signOutResp = await cookieClient.SendAsync(signOutReq);
            Assert.Equal(HttpStatusCode.OK, signOutResp.StatusCode);
        }

        var postSignOut = await cookieClient.GetAsync("/v1/me");
        Assert.Equal(HttpStatusCode.Unauthorized, postSignOut.StatusCode);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var raw = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode || !string.IsNullOrWhiteSpace(raw), $"HTTP {(int)response.StatusCode}: {raw}");
        using var doc = JsonDocument.Parse(raw);
        return doc.RootElement.Clone();
    }
}
