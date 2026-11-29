using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using BuildZync.Api;
using BuildZync.Api.Authentication;
using BuildZync.Api.Endpoints.Tender;
using BuildZync.Application.Identity.Onboarding;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.Identity;
using BuildZync.Contracts.Modules.Tender;
using BuildZync.Contracts.Modules.Tender.Proposed;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Full Angular Web Contractor &amp; Site Supervisor (&lt;-&gt; .NET 10 + PostgreSQL 19) end-to-end parity verification covering:
/// registration + OTP + sign-in + CSRF/refresh, public directory, company profile &amp; AI vault,
/// tender inbox -&gt; accept -&gt; quote -&gt; submit -&gt; clarification -&gt; agreement sign,
/// WBS tasks, documents (role redaction), procurement (403 PM self-attest -&gt; Supervisor GRN -&gt; PM resolve),
/// finance claims/expenses/verify/dispute, variations (once-only baseline), handover, workforce/attendance/muster/daily reports,
/// chat isolation, notifications, staff invitations, and sign-out.
/// </summary>
[Collection("LivePostgresE2e")]
[Trait("Stakeholder", "Contractor")]
public sealed class ContractorWebParityPostgresE2eTests
{
    private const string Issuer = "https://contractor-e2e.buildzync.test/auth";
    private const string WebContractorOrigin = "http://localhost:4200";

    private sealed class CaptureSink : IOtpNotificationSink
    {
        public Dictionary<string, string> OtpByEmail { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> InviteUrlByEmail { get; } = new(StringComparer.OrdinalIgnoreCase);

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

        public Task DeliverStaffInvitationAsync(
            string email,
            string fullName,
            string organisationName,
            string role,
            string activationUrl,
            DateTimeOffset expiresAt,
            CancellationToken cancellationToken = default)
        {
            InviteUrlByEmail[email] = activationUrl;
            return Task.CompletedTask;
        }
    }

    [LocalPostgresE2eFact]
    public async Task Web_Contractor_Full_End_To_End_Postgres_Parity_Passes()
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
            builder.UseSetting("BuildZync:Session:AllowedOrigins:0", WebContractorOrigin);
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

        var ownerId = $"usr_wcown_{suffix}";
        var supId = $"usr_wcsup_{suffix}";
        var adminId = $"usr_wcadm_{suffix}";
        var tenderProjectId = $"prj_wctnd_{suffix}";
        var tenderRoundId = $"trnd_wc_{suffix}";
        var pmEmail = $"wc-pm-{suffix}@buildzync.test";
        var supEmail = $"wc-sup-{suffix}@buildzync.test";

        string ownerJwt;
        string supJwt;
        string adminJwt;

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            await db.Database.MigrateAsync();

            var tokenIssuer = scope.ServiceProvider.GetRequiredService<BuildZyncAccessTokenIssuer>();

            db.Users.AddRange(
                new User
                {
                    Id = ownerId,
                    FullName = "Malini Perera",
                    Email = $"wc-owner-{suffix}@buildzync.test",
                    Phone = "+94771001111",
                    PasswordHash = hasher.HashPassword("OwnerStrong#2026!"),
                    AccountCategory = AccountCategories.ProjectOwner,
                    AccountState = AccountStates.Active,
                    RegisteredAt = now.AddDays(-10),
                    TokenVersion = 1
                },
                new User
                {
                    Id = adminId,
                    FullName = "Governance Admin",
                    Email = $"wc-admin-{suffix}@buildzync.test",
                    Phone = "+94771002222",
                    PasswordHash = hasher.HashPassword("AdminStrong#2026!"),
                    AccountCategory = AccountCategories.PlatformAdmin,
                    AccountState = AccountStates.Active,
                    MfaEnabled = true,
                    RegisteredAt = now.AddDays(-60),
                    TokenVersion = 1
                });
            await db.SaveChangesAsync();

            var famOwn = $"fam_wc_own_{suffix}";
            var famAdm = $"fam_wc_adm_{suffix}";
            db.Set<AuthSession>().AddRange(
                new AuthSession
                {
                    Id = $"sess_wc_own_{suffix}",
                    UserId = ownerId,
                    FamilyId = famOwn,
                    RefreshTokenHash = $"h_own_{suffix}",
                    CreatedAt = now,
                    ExpiresAt = now.AddHours(4),
                    FamilyExpiresAt = now.AddDays(1),
                    UserTokenVersion = 1,
                    LastUsedAt = now
                },
                new AuthSession
                {
                    Id = $"sess_wc_adm_{suffix}",
                    UserId = adminId,
                    FamilyId = famAdm,
                    RefreshTokenHash = $"h_adm_{suffix}",
                    CreatedAt = now,
                    ExpiresAt = now.AddHours(4),
                    FamilyExpiresAt = now.AddDays(1),
                    UserTokenVersion = 1,
                    MfaVerifiedAt = now,
                    LastUsedAt = now
                });
            await db.SaveChangesAsync();

            ownerJwt = tokenIssuer.Issue(new TrustedSessionIdentity(ownerId, AccountCategories.ProjectOwner, AccountStates.Active, famOwn, false), now).Value;
            adminJwt = tokenIssuer.Issue(new TrustedSessionIdentity(adminId, AccountCategories.PlatformAdmin, AccountStates.Active, famAdm, true), now).Value;
        }

        // CookieContainer-enabled Angular Web Contractor client
        using var pmCookieClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost/"),
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        pmCookieClient.DefaultRequestHeaders.TryAddWithoutValidation("Origin", WebContractorOrigin);

        // 1. CORS Preflight + Registration -> OTP -> Verify -> Cookie Sign-In -> CSRF/Refresh
        using (var preflightReq = new HttpRequestMessage(HttpMethod.Options, "/v1/contractor/company"))
        {
            preflightReq.Headers.TryAddWithoutValidation("Origin", WebContractorOrigin);
            preflightReq.Headers.TryAddWithoutValidation("Access-Control-Request-Method", "PATCH");
            preflightReq.Headers.TryAddWithoutValidation("Access-Control-Request-Headers", "authorization,content-type,idempotency-key,x-correlation-id,if-match,x-csrf-token");
            using var preflightResp = await pmCookieClient.SendAsync(preflightReq);
            Assert.True(preflightResp.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.OK);
            Assert.True(preflightResp.Headers.TryGetValues("Access-Control-Allow-Origin", out var origins) && origins.Contains(WebContractorOrigin));
        }

        var regRes = await pmCookieClient.PostAsJsonAsync("/v1/auth/contractor/register", new ContractorRegisterRequest(
            "Dinesh Jayawardena",
            pmEmail,
            "+94773334444",
            $"Lanka Prime Contractors {suffix} Pvt Ltd",
            "Colombo",
            "PmStrong#2026!",
            TradingName: $"Prime Builders {suffix}",
            BusinessRegNo: $"BRN-WC-{suffix}",
            CidaGrade: "C2",
            HeadOfficeAddress: "145 Ward Place, Colombo 07"));
        Assert.Equal(HttpStatusCode.Created, regRes.StatusCode);
        var regJson = await ReadJsonAsync(regRes);
        var pmId = regJson.GetProperty("userId").GetString()!;
        var orgId = regJson.GetProperty("organisationId").GetString()!;

        var otp = capture.OtpByEmail[pmEmail];
        var verifyOtpRes = await pmCookieClient.PostAsJsonAsync("/v1/auth/mfa/verify",
            new ContractorVerifyOtpRequest(Email: pmEmail, Code: otp, ClientPlatform: "AngularContractor"));
        Assert.Equal(HttpStatusCode.OK, verifyOtpRes.StatusCode);

        var signInRes = await pmCookieClient.PostAsJsonAsync("/v1/auth/sign-in",
            new ContractorSignInRequest(pmEmail, "PmStrong#2026!", "AngularContractor"));
        Assert.Equal(HttpStatusCode.OK, signInRes.StatusCode);
        var signInJson = await ReadJsonAsync(signInRes);
        var pmAccessToken = ExtractAccessToken(signInJson);
        pmCookieClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pmAccessToken);

        var csrfRes = await pmCookieClient.GetAsync("/v1/auth/session/csrf");
        Assert.Equal(HttpStatusCode.OK, csrfRes.StatusCode);
        var csrfToken = (await ReadJsonAsync(csrfRes)).GetProperty("csrfToken").GetString()!;

        using (var refreshReq = new HttpRequestMessage(HttpMethod.Post, "/v1/auth/session/refresh"))
        {
            refreshReq.Content = JsonContent.Create(new { });
            refreshReq.Headers.TryAddWithoutValidation("X-CSRF-Token", csrfToken);
            using var refreshResp = await pmCookieClient.SendAsync(refreshReq);
            Assert.Equal(HttpStatusCode.OK, refreshResp.StatusCode);
            pmAccessToken = ExtractAccessToken(await ReadJsonAsync(refreshResp));
            pmCookieClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pmAccessToken);
        }

        // 2. Company Profile, Service Categories, Portfolio, Verification -> Admin Approval -> AI Vault -> Public Directory
        var catsJson = await ReadJsonAsync(await pmCookieClient.GetAsync("/v1/contractor/company/service-categories"));
        Assert.True(catsJson.GetProperty("items").GetArrayLength() >= 1);

        var companyPatch = await ReadJsonAsync(await pmCookieClient.PatchAsJsonAsync("/v1/contractor/company", new
        {
            tradingName = $"Prime Builders {suffix} Updated",
            bio = "Structural & turnkey residential builders",
            experienceYears = 12,
            serviceCategories = new[] { "Residential" },
            serviceDistricts = new[] { "Colombo", "Gampaha" }
        }));
        Assert.Equal($"Prime Builders {suffix} Updated", companyPatch.GetProperty("tradingName").GetString());

        var pfRes = await pmCookieClient.PostAsJsonAsync("/v1/contractor/company/portfolio", new
        {
            title = "Nawala Luxury Residence",
            category = "Residential",
            completionYear = "2025",
            projectSize = "4200 sqft",
            description = "Turnkey 3-storey villa"
        });
        Assert.Equal(HttpStatusCode.Created, pfRes.StatusCode);
        var pfId = (await ReadJsonAsync(pfRes)).GetProperty("id").GetString()!;
        Assert.Equal(HttpStatusCode.NoContent, (await pmCookieClient.DeleteAsync($"/v1/contractor/company/portfolio/{pfId}")).StatusCode);

        var verRes = await pmCookieClient.PostAsJsonAsync("/v1/contractor/company/verification", new
        {
            cidaDocUrl = "https://vault.local/cida.pdf",
            brnDocUrl = "https://vault.local/brn.pdf",
            taxClearanceUrl = "https://vault.local/tax.pdf"
        });
        Assert.True(verRes.IsSuccessStatusCode);
        var verId = (await ReadJsonAsync(verRes)).GetProperty("id").GetString()!;

        using var admClient = factory.CreateClient();
        admClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
        var admRowVer = 1;
        foreach (var code in new[] { "CHK-BRN", "CHK-CIDA", "CHK-TAX", "CHK-ID" })
        {
            using var chkReq = new HttpRequestMessage(HttpMethod.Patch, $"/v1/admin/verification-submissions/{verId}/checklist");
            chkReq.Headers.TryAddWithoutValidation("If-Match", $"\"{admRowVer}\"");
            chkReq.Content = JsonContent.Create(new { code, @checked = true, notes = "Verified", expectedRowVersion = admRowVer });
            using var chkResp = await admClient.SendAsync(chkReq);
            Assert.Equal(HttpStatusCode.OK, chkResp.StatusCode);
            admRowVer++;
        }
        using (var decReq = new HttpRequestMessage(HttpMethod.Post, $"/v1/admin/verification-submissions/{verId}/decision"))
        {
            decReq.Headers.TryAddWithoutValidation("If-Match", $"\"{admRowVer}\"");
            decReq.Content = JsonContent.Create(new { decision = "Verified", reason = "Approved for tendering", expectedRowVersion = admRowVer });
            using var decResp = await admClient.SendAsync(decReq);
            Assert.Equal(HttpStatusCode.OK, decResp.StatusCode);
        }

        var pubJson = await ReadJsonAsync(await factory.CreateClient().GetAsync("/v1/public/contractors"));
        Assert.Contains(pubJson.GetProperty("items").EnumerateArray(), x => x.GetProperty("organisationId").GetString() == orgId);

        var vaultPut = await ReadJsonAsync(await pmCookieClient.PutAsJsonAsync("/v1/contractor/company/ai-vault", new
        {
            pricingStyle = "Balanced",
            baseRatePerSqFtLkr = 8800,
            targetProfitMarginPct = 12,
            overheadPct = 7,
            masonDailyRateLkr = 4600,
            helperDailyRateLkr = 3100,
            preferredFinishBrands = "Tokyo Super & Rocell",
            warrantyMonths = 18
        }));
        Assert.True(vaultPut.GetProperty("success").GetBoolean());
        var vaultGet = await ReadJsonAsync(await pmCookieClient.GetAsync("/v1/contractor/company/ai-vault"));
        Assert.Equal(8800, vaultGet.GetProperty("baseRatePerSqFtLkr").GetInt32());

        var vDocRes = await pmCookieClient.PostAsJsonAsync("/v1/contractor/company/ai-vault/documents", new
        {
            title = "Standard Concrete Rates 2026",
            docType = "PastBOQ",
            mimeType = "application/pdf",
            fileName = "concrete-rates.pdf"
        });
        Assert.Equal(HttpStatusCode.Created, vDocRes.StatusCode);
        var vDocId = (await ReadJsonAsync(vDocRes)).GetProperty("id").GetString()!;
        Assert.Equal(HttpStatusCode.NoContent, (await pmCookieClient.DeleteAsync($"/v1/contractor/company/ai-vault/documents/{vDocId}")).StatusCode);

        // 3. Tender Inbox -> Accept -> Quote Create/PATCH/Submit -> Clarification -> Select & Dual Sign Agreement
        using var ownerClient = factory.CreateClient();
        ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerJwt);

        var ownProjRes = await ownerClient.PostAsJsonAsync("/v1/owner/projects", new OwnerProjectWriteRequest
        {
            Title = $"Dehiwala Residence {suffix}",
            District = "Colombo",
            Location = "Dehiwala",
            ProjectType = "Residential"
        });
        Assert.Equal(HttpStatusCode.Created, ownProjRes.StatusCode);
        tenderProjectId = (await ReadJsonAsync(ownProjRes)).GetProperty("projectId").GetString()!;
        await ownerClient.PostAsJsonAsync($"/v1/owner/projects/{tenderProjectId}/mark-tender-ready", new { });

        var tendRes = await ownerClient.PostAsJsonAsync($"/v1/owner/projects/{tenderProjectId}/tenders", new
        {
            mode = "DirectQuotation",
            contractorOrgIds = new[] { orgId },
            discloseBudget = false,
            submissionDeadline = DateOnly.FromDateTime(now.UtcDateTime.AddDays(14)).ToString("yyyy-MM-dd")
        });
        Assert.Equal(HttpStatusCode.Created, tendRes.StatusCode);
        var tendJson = await ReadJsonAsync(tendRes);
        tenderRoundId = tendJson.GetProperty("tenderRoundId").GetString()!;
        var invId = tendJson.GetProperty("invitations")[0].GetProperty("invitationId").GetString()!;

        var inboxJson = await ReadJsonAsync(await pmCookieClient.GetAsync("/v1/contractor/tenders/inbox"));
        Assert.Contains(inboxJson.GetProperty("items").EnumerateArray(), t => t.GetProperty("invitationId").GetString() == invId);

        Assert.Equal(HttpStatusCode.OK, (await pmCookieClient.PostAsync($"/v1/contractor/tenders/{invId}/accept", null)).StatusCode);

        var quoteBody = new QuotationWriteRequest
        {
            ProposedDurationMonths = 10,
            PaymentTermsText = "{\"inclusions\":[\"CIDA Supervision\"],\"exclusions\":[\"Furniture\"]}",
            ValidityDays = 45,
            ProposedStartDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(15)).ToString("yyyy-MM-dd"),
            EstimatedCompletionDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(315)).ToString("yyyy-MM-dd"),
            BoqLines = [new QuotationLineRequest { ItemCode = "01", Description = "Substructure & Raft", Unit = "LS", Quantity = "1", RateMinorUnits = "650000000", AmountMinorUnits = "650000000", SortOrder = 1 }]
        };
        var qRes = await pmCookieClient.PostAsJsonAsync($"/v1/contractor/tenders/{invId}/quotes", quoteBody);
        Assert.Equal(HttpStatusCode.Created, qRes.StatusCode);
        var qId = (await ReadJsonAsync(qRes)).GetProperty("quotationId").GetString()!;
        var qEtag1 = qRes.Headers.ETag?.ToString() ?? "\"1\"";

        using (var patchReq = new HttpRequestMessage(HttpMethod.Patch, $"/v1/contractor/quotations/{qId}"))
        {
            patchReq.Headers.TryAddWithoutValidation("If-Match", qEtag1);
            patchReq.Content = JsonContent.Create(quoteBody);
            using var patchResp = await pmCookieClient.SendAsync(patchReq);
            Assert.Equal(HttpStatusCode.OK, patchResp.StatusCode);
            qEtag1 = patchResp.Headers.ETag?.ToString() ?? "\"2\"";
        }
        using (var subReq = new HttpRequestMessage(HttpMethod.Post, $"/v1/contractor/quotations/{qId}/submit"))
        {
            subReq.Headers.TryAddWithoutValidation("If-Match", qEtag1);
            subReq.Content = JsonContent.Create(new { });
            using var subResp = await pmCookieClient.SendAsync(subReq);
            Assert.Equal(HttpStatusCode.OK, subResp.StatusCode);
        }

        var clrRes = await pmCookieClient.PostAsJsonAsync("/v1/tender-clarifications", new { quotationId = qId, messageText = "Confirm municipal water tap-off." });
        Assert.True(clrRes.IsSuccessStatusCode);

        var selRes = await ownerClient.PostAsJsonAsync($"/v1/owner/projects/{tenderProjectId}/tenders/{tenderRoundId}/quotes/{qId}/select",
            new { quotationVersion = 1, agreedContractSumMinorUnits = 650000000L });
        Assert.True(selRes.IsSuccessStatusCode);

        var agrGetRes = await pmCookieClient.GetAsync($"/v1/contractor/tenders/{invId}/agreement");
        Assert.Equal(HttpStatusCode.OK, agrGetRes.StatusCode);
        var agrJson = await ReadJsonAsync(agrGetRes);
        var agrId = agrJson.GetProperty("agreementId").GetString()!;
        var agrVer = agrJson.GetProperty("version").GetInt32();
        var agrFp = agrJson.GetProperty("fingerprint").GetString()!;
        var agrRowVer = long.Parse(agrJson.GetProperty("rowVersion").GetString()!);

        var ownSignJson = await ReadJsonAsync(await ownerClient.PostAsJsonAsync($"/v1/owner/agreements/{agrId}/sign",
            new { expectedVersion = agrVer, expectedFingerprint = agrFp, expectedRowVersion = agrRowVer }));
        var rvAfterOwn = long.Parse(ownSignJson.GetProperty("rowVersion").GetString()!);

        var pmSignJson = await ReadJsonAsync(await pmCookieClient.PostAsJsonAsync($"/v1/contractor/agreements/{agrId}/sign",
            new { expectedVersion = agrVer, expectedFingerprint = agrFp, expectedRowVersion = rvAfterOwn }));
        Assert.True(pmSignJson.GetProperty("isActivated").GetBoolean());

        // 4. Seed & Invite Site Supervisor + Active Execution Workflows
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var tokenIssuer = scope.ServiceProvider.GetRequiredService<BuildZyncAccessTokenIssuer>();
            var famSup = $"fam_wc_sup_{suffix}";

            db.Users.Add(new User
            {
                Id = supId,
                FullName = "Nishantha Kumara",
                Email = supEmail,
                Phone = "+94774445555",
                PasswordHash = hasher.HashPassword("SupStrong#2026!"),
                AccountCategory = AccountCategories.SiteSupervisor,
                AccountState = AccountStates.Active,
                OrganisationId = orgId,
                RegisteredAt = now,
                TokenVersion = 1
            });
            db.Set<OrganisationMembership>().Add(new OrganisationMembership
            {
                Id = $"om_sup_{suffix}",
                OrgId = orgId,
                UserId = supId,
                MembershipRole = AccountCategories.SiteSupervisor,
                Status = "Active",
                JoinedAt = now,
                CreatedAt = now
            });
            db.Set<StaffAssignment>().Add(new StaffAssignment
            {
                Id = $"sa_sup_{suffix}",
                OrgId = orgId,
                UserId = supId,
                ProjectId = tenderProjectId,
                AssignedRole = AccountCategories.SiteSupervisor,
                IsActive = true,
                AssignedByUserId = pmId,
                AssignedAt = now
            });
            db.Set<ProjectMembership>().Add(new ProjectMembership
            {
                Id = $"pm_sup_{suffix}",
                ProjectId = tenderProjectId,
                UserId = supId,
                OrgId = orgId,
                Role = AccountCategories.SiteSupervisor,
                Status = "Active",
                CreatedAt = now
            });
            db.Set<Notification>().Add(new Notification
            {
                Id = $"ntf_wc_pm_{suffix}",
                RecipientUserId = pmId,
                ProjectId = tenderProjectId,
                Category = "Approvals",
                Title = "Agreement Activated",
                Body = "Project execution unlocked.",
                DeepLinkRoute = $"/projects/{tenderProjectId}",
                SourceEntityType = "agreement",
                SourceEntityId = agrId,
                IsRead = false,
                CreatedAt = now
            });
            db.Set<AuthSession>().Add(new AuthSession
            {
                Id = $"sess_wc_sup_{suffix}",
                UserId = supId,
                FamilyId = famSup,
                RefreshTokenHash = $"h_sup_{suffix}",
                CreatedAt = now,
                ExpiresAt = now.AddHours(4),
                FamilyExpiresAt = now.AddDays(1),
                UserTokenVersion = 1,
                LastUsedAt = now
            });
            await db.SaveChangesAsync();

            supJwt = tokenIssuer.Issue(new TrustedSessionIdentity(supId, AccountCategories.SiteSupervisor, AccountStates.Active, famSup, false), now).Value;
        }

        using var supClient = factory.CreateClient();
        supClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", supJwt);

        // 5. WBS Milestones, Tasks, Supervisor Evidence & PM Publish
        var msJson = await ReadJsonAsync(await pmCookieClient.PostAsJsonAsync($"/v1/contractor/projects/{tenderProjectId}/milestones", new
        {
            title = "Ground Floor Structural Slab",
            phaseName = "Superstructure"
        }));
        var msId = msJson.GetProperty("id").GetString()!;

        var taskJson = await ReadJsonAsync(await pmCookieClient.PostAsJsonAsync($"/v1/contractor/projects/{tenderProjectId}/tasks", new
        {
            milestoneId = msId,
            title = "Slab Reinforcement & Concreting",
            assignedSupervisorId = supId,
            assigneeName = "Nishantha Kumara",
            instructionText = "Verify T16 bar lap length."
        }));
        var taskId = taskJson.GetProperty("id").GetString()!;

        Assert.Equal(HttpStatusCode.OK, (await supClient.PostAsJsonAsync($"/v1/supervisor/projects/{tenderProjectId}/tasks/{taskId}/acknowledge", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await supClient.PostAsJsonAsync($"/v1/supervisor/projects/{tenderProjectId}/tasks/{taskId}/blocker", new { category = "Weather Interruption", reason = "Afternoon monsoon rain" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await supClient.PostAsJsonAsync($"/v1/supervisor/projects/{tenderProjectId}/tasks/{taskId}/resolve-blocker", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await supClient.PostAsJsonAsync($"/v1/supervisor/projects/{tenderProjectId}/tasks/{taskId}/submit-completion", new { photos = new[] { "https://cdn.buildzync.test/slab-v1.jpg" }, notes = "Pour finished" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await pmCookieClient.PostAsJsonAsync($"/v1/contractor/projects/{tenderProjectId}/wbs/tasks/{taskId}/return", new { reason = "Upload curing ponding photo" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await supClient.PostAsJsonAsync($"/v1/supervisor/projects/{tenderProjectId}/tasks/{taskId}/submit-completion", new { photos = new[] { "https://cdn.buildzync.test/slab-v2.jpg" }, notes = "Curing started" })).StatusCode);

        var pubTaskJson = await ReadJsonAsync(await pmCookieClient.PostAsJsonAsync($"/v1/contractor/projects/{tenderProjectId}/wbs/tasks/{taskId}/publish", new { }));
        Assert.Equal("Published", pubTaskJson.GetProperty("status").GetString());

        var rectRes = await pmCookieClient.PostAsJsonAsync($"/v1/contractor/projects/{tenderProjectId}/wbs/tasks/{taskId}/rectify", new
        {
            title = "Touch up soffit honeycomb",
            instructionText = "Apply non-shrink grout before plastering"
        });
        Assert.Equal(HttpStatusCode.Created, rectRes.StatusCode);

        // 6. Documents & Role Isolation (Supervisor sees technical Drawings, NOT Commercial BOQ/Contract)
        var drawUpload = await ReadJsonAsync(await pmCookieClient.PostAsJsonAsync($"/v1/contractor/projects/{tenderProjectId}/documents/upload", new
        {
            title = "Structural Slab Drawing S-04",
            category = "Structural",
            revision = "v1.0",
            fileName = "S-04.pdf",
            publishImmediately = true
        }));
        var boqUpload = await ReadJsonAsync(await pmCookieClient.PostAsJsonAsync($"/v1/contractor/projects/{tenderProjectId}/documents/upload", new
        {
            title = "Confidential Tender BOQ",
            category = "BOQ",
            revision = "v1.0",
            fileName = "boq-secret.pdf",
            publishImmediately = false
        }));
        Assert.Contains(boqUpload.GetProperty("items").EnumerateArray(), d => d.GetProperty("category").GetString() == "BOQ");
        var supDocsJson = await ReadJsonAsync(await supClient.GetAsync($"/v1/contractor/projects/{tenderProjectId}/documents"));
        Assert.DoesNotContain(supDocsJson.GetProperty("items").EnumerateArray(), d => d.GetProperty("category").GetString() == "BOQ");
        Assert.Contains(supDocsJson.GetProperty("items").EnumerateArray(), d => d.GetProperty("category").GetString() == "Structural");

        // 7. Procurement Segregation of Duties (PM self-attest blocked 403 -> Supervisor GRN -> PM Resolve)
        var mrJson = await ReadJsonAsync(await supClient.PostAsJsonAsync($"/v1/contractor/projects/{tenderProjectId}/procurement/requests", new
        {
            materialName = "Tokyo Super OPC Cement",
            unit = "Bags",
            requestedQty = 100m,
            needByDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(3)).ToString("yyyy-MM-dd")
        }));
        var mrId = mrJson.GetProperty("id").GetString()!;
        var poJson = await ReadJsonAsync(await pmCookieClient.PostAsJsonAsync($"/v1/contractor/projects/{tenderProjectId}/procurement/purchase-orders", new
        {
            materialRequestId = mrId,
            vendorId = "ven_auto",
            vendorName = "Lanka Hardware",
            materialName = "Tokyo Super OPC Cement",
            unit = "Bags",
            orderedQty = 100m,
            unitPriceLkr = 2450m
        }));
        var poId = poJson.GetProperty("id").GetString()!;

        var pmSelfAttestRes = await pmCookieClient.PostAsJsonAsync($"/v1/contractor/projects/{tenderProjectId}/procurement/receipts", new
        {
            poId,
            deliveryNoteNo = "DN-PM-BLOCK",
            acceptedQty = 100m
        });
        Assert.Equal(HttpStatusCode.Forbidden, pmSelfAttestRes.StatusCode);

        var supGrnRes = await supClient.PostAsJsonAsync($"/v1/contractor/projects/{tenderProjectId}/procurement/receipts", new
        {
            poId,
            deliveryNoteNo = $"DN-WC-{suffix}",
            acceptedQty = 95m,
            damagedQty = 5m,
            rejectedQty = 0m,
            photoUrls = new[] { "https://cdn.buildzync.test/grn-damaged.jpg" },
            notes = "5 bags wet"
        });
        Assert.Equal(HttpStatusCode.Created, supGrnRes.StatusCode);
        var grnId = (await ReadJsonAsync(supGrnRes)).GetProperty("id").GetString()!;

        var resGrn = await ReadJsonAsync(await pmCookieClient.PostAsJsonAsync($"/v1/contractor/projects/{tenderProjectId}/procurement/receipts/{grnId}/resolve", new
        {
            resolutionNotes = "Vendor replaced 5 wet bags."
        }));
        Assert.False(resGrn.GetProperty("pmDisputed").GetBoolean());
        Assert.Equal("Vendor replaced 5 wet bags.", resGrn.GetProperty("disputeResolutionNotes").GetString());

        // 8. Finance Claims, Expenses, Payment Verify & Dispute + Variation Once-Only Baseline
        var clmRes = await pmCookieClient.PostAsJsonAsync($"/v1/contractor/projects/{tenderProjectId}/claims", new
        {
            title = "Slab Milestone Progress Claim",
            claimType = "MilestoneProgress",
            milestoneId = msId,
            baseAmountLkr = 2500000L
        });
        Assert.Equal(HttpStatusCode.Created, clmRes.StatusCode);
        var clmId = (await ReadJsonAsync(clmRes)).GetProperty("id").GetString()!;
        Assert.True((await ownerClient.PostAsJsonAsync($"/v1/owner/projects/{tenderProjectId}/claims/{clmId}/approve", new { })).IsSuccessStatusCode);

        var pay1Json = await ReadJsonAsync(await ownerClient.PostAsJsonAsync($"/v1/owner/projects/{tenderProjectId}/payments", new
        {
            claimId = clmId,
            paymentRef = $"PAY-WC1-{suffix}",
            paymentMethod = "BankTransfer",
            bankName = "Commercial Bank",
            amountPaidMinorUnits = 1500000_00L,
            paymentDate = DateOnly.FromDateTime(now.UtcDateTime).ToString("yyyy-MM-dd")
        }));
        var pay1Id = pay1Json.GetProperty("id").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await pmCookieClient.PostAsJsonAsync($"/v1/contractor/payments/{pay1Id}/verify", new { actualAmountLkr = 1500000L })).StatusCode);

        var pay2Json = await ReadJsonAsync(await ownerClient.PostAsJsonAsync($"/v1/owner/projects/{tenderProjectId}/payments", new
        {
            claimId = clmId,
            paymentRef = $"PAY-WC2-{suffix}",
            paymentMethod = "BankTransfer",
            bankName = "HNB",
            amountPaidMinorUnits = 500000_00L,
            paymentDate = DateOnly.FromDateTime(now.UtcDateTime).ToString("yyyy-MM-dd")
        }));
        var pay2Id = pay2Json.GetProperty("id").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await pmCookieClient.PostAsJsonAsync($"/v1/contractor/payments/{pay2Id}/dispute", new { disputeNotes = "Reference mismatch on bank statement" })).StatusCode);

        var expRes = await pmCookieClient.PostAsJsonAsync($"/v1/contractor/projects/{tenderProjectId}/expenses", new
        {
            category = "Machinery",
            description = "Concrete pump hire 1 day",
            amountLkr = 85000L,
            paymentMode = "BankTransfer",
            paidTo = "Ceylon Plant Hire",
            expenseDate = DateOnly.FromDateTime(now.UtcDateTime).ToString("yyyy-MM-dd")
        });
        Assert.Equal(HttpStatusCode.Created, expRes.StatusCode);

        // Variation once-only baseline invariant
        var varDraftJson = await ReadJsonAsync(await pmCookieClient.PostAsJsonAsync($"/v1/contractor/projects/{tenderProjectId}/variations", new
        {
            title = "Waterproofing Membrane Upgrade",
            category = "ScopeUpgrade",
            costImpactLkr = 400000L,
            scheduleDays = 3,
            justification = "Terrace durability upgrade",
            isDraft = true
        }));
        var varId = varDraftJson.GetProperty("id").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await pmCookieClient.PatchAsJsonAsync($"/v1/contractor/projects/{tenderProjectId}/variations/{varId}", new { costImpactLkr = 450000L })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await pmCookieClient.PostAsJsonAsync($"/v1/contractor/projects/{tenderProjectId}/variations/{varId}/pm-submit", new { })).StatusCode);

        // Contract value remains 6500000 before Owner decision
        var finBefore = await ReadJsonAsync(await pmCookieClient.GetAsync($"/v1/contractor/projects/{tenderProjectId}/finance"));
        Assert.Equal(6500000m, finBefore.GetProperty("baselineContractLkr").GetDecimal());

        Assert.True((await ownerClient.PostAsJsonAsync($"/v1/owner/projects/{tenderProjectId}/variations/{varId}/decide", new { approved = true, reason = "Approved upgrade" })).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.OK, (await pmCookieClient.PostAsJsonAsync($"/v1/contractor/projects/{tenderProjectId}/variations/{varId}/pm-apply-baseline", new { })).StatusCode);
        // Second apply returns 409 Conflict
        Assert.Equal(HttpStatusCode.Conflict, (await pmCookieClient.PostAsJsonAsync($"/v1/contractor/projects/{tenderProjectId}/variations/{varId}/pm-apply-baseline", new { })).StatusCode);
        var finAfter = await ReadJsonAsync(await pmCookieClient.GetAsync($"/v1/contractor/projects/{tenderProjectId}/finance"));
        Assert.Equal(6950000m, finAfter.GetProperty("revisedContractValueLkr").GetDecimal());

        // 9. Handover Package + Workforce/Muster/Daily Reports + Chat Isolation + Notifications + Sign-Out
        var hndRes = await pmCookieClient.PostAsJsonAsync($"/v1/contractor/projects/{tenderProjectId}/handover/package", new
        {
            action = "addChecklistItem",
            title = "Completion Certificate",
            category = "Municipal",
            isRequired = true
        });
        Assert.Equal(HttpStatusCode.OK, hndRes.StatusCode);

        var today = DateOnly.FromDateTime(now.UtcDateTime).ToString("yyyy-MM-dd");
        var wfJson = await ReadJsonAsync(await supClient.PostAsJsonAsync($"/v1/supervisor/projects/{tenderProjectId}/workers", new
        {
            fullName = "Kamal Wijesinghe",
            trade = "Mason",
            phone = "+94775556666"
        }));
        var wfId = wfJson.GetProperty("id").GetString()!;
        Assert.Equal(HttpStatusCode.Created, (await supClient.PostAsJsonAsync($"/v1/supervisor/projects/{tenderProjectId}/attendance", new { workerId = wfId, date = today, status = "Present" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await supClient.PostAsJsonAsync($"/v1/supervisor/projects/{tenderProjectId}/attendance/muster-photo", new { date = today, photoUrl = "https://cdn.buildzync.test/muster-wc.jpg" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await pmCookieClient.PostAsJsonAsync($"/v1/supervisor/projects/{tenderProjectId}/attendance/muster-photo/verify", new { date = today, approve = true, pmNotes = "All clear" })).StatusCode);

        var drJson = await ReadJsonAsync(await supClient.PostAsJsonAsync($"/v1/supervisor/projects/{tenderProjectId}/daily-reports/submit-log", new
        {
            reportDate = today,
            weatherCondition = "Clear",
            summaryOfWork = "Completed beam formwork inspection",
            labourHeadcount = 12,
            photos = new[] { "https://cdn.buildzync.test/beam.jpg" }
        }));
        var drId = drJson.GetProperty("id").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await pmCookieClient.PostAsJsonAsync($"/v1/supervisor/projects/{tenderProjectId}/daily-reports/{drId}/pm-review", new { notes = "Good" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await pmCookieClient.PostAsJsonAsync($"/v1/supervisor/projects/{tenderProjectId}/daily-reports/{drId}/pm-publish", new { })).StatusCode);

        // Chat channel isolation: Supervisor cannot post in OwnerContractor channel
        var supOwnerChatRes = await supClient.PostAsJsonAsync($"/v1/contractor/projects/{tenderProjectId}/chat/messages", new
        {
            bodyText = "Supervisor leak attempt",
            channel = "OwnerContractor"
        });
        Assert.Equal(HttpStatusCode.Forbidden, supOwnerChatRes.StatusCode);

        var pmOwnerChatRes = await pmCookieClient.PostAsJsonAsync($"/v1/contractor/projects/{tenderProjectId}/chat/messages", new
        {
            bodyText = "PM weekly progress update",
            channel = "OwnerContractor"
        });
        Assert.Equal(HttpStatusCode.Created, pmOwnerChatRes.StatusCode);

        // Notifications + Staff Invitation + Sign Out
        var ntfJson = await ReadJsonAsync(await pmCookieClient.GetAsync("/v1/contractor/notifications"));
        Assert.True(ntfJson.GetProperty("items").GetArrayLength() >= 1);
        Assert.Equal(HttpStatusCode.OK, (await pmCookieClient.PostAsJsonAsync($"/v1/contractor/notifications/ntf_wc_pm_{suffix}/read", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await pmCookieClient.PostAsJsonAsync("/v1/contractor/notifications/read-all", new { })).StatusCode);

        var invStaffRes = await pmCookieClient.PostAsJsonAsync("/v1/contractor/staff/invitations", new
        {
            fullName = "Samantha Silva",
            email = $"inv-wc-{suffix}@buildzync.test",
            phone = "+94779998888",
            role = "SiteEngineer",
            assignedProjectIds = new[] { tenderProjectId }
        });
        Assert.True(invStaffRes.IsSuccessStatusCode);

        using (var signOutReq = new HttpRequestMessage(HttpMethod.Post, "/v1/auth/sign-out"))
        {
            signOutReq.Content = JsonContent.Create(new { });
            signOutReq.Headers.TryAddWithoutValidation("X-CSRF-Token", csrfToken);
            using var signOutResp = await pmCookieClient.SendAsync(signOutReq);
            Assert.Equal(HttpStatusCode.OK, signOutResp.StatusCode);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await pmCookieClient.GetAsync("/v1/me")).StatusCode);
    }

    private static string ExtractAccessToken(JsonElement json)
    {
        if (json.TryGetProperty("accessToken", out var top) && top.ValueKind == JsonValueKind.String)
        {
            return top.GetString()!;
        }
        return json.GetProperty("session").GetProperty("accessToken").GetString()!;
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var raw = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode || !string.IsNullOrWhiteSpace(raw), $"HTTP {(int)response.StatusCode}: {raw}");
        using var doc = JsonDocument.Parse(raw);
        return doc.RootElement.Clone();
    }
}
