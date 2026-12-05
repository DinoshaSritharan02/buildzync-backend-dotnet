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
using BuildZync.Contracts.Modules.Tender;
using BuildZync.Contracts.Modules.Tender.Proposed;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit.Abstractions;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Zero-cheat 4-Role Real-Time End-to-End Test up to Active Project Activation:
/// Platform Admin + Contractor PM + Project Owner (Flutter contract) + Site Supervisor.
/// Every role authenticates via real HTTP auth/OTP/MFA/invitation endpoints and uses the exact
/// request/response shapes expected by the live Angular and Flutter frontends.
/// </summary>
[Collection("LivePostgresE2e")]
[Trait("Stakeholder", "Shared")]
public sealed class FourRoleActiveProjectE2eTests(ITestOutputHelper output)
{
    private const string Issuer = "https://four-role-e2e.buildzync.test/auth";
    private const string ContractorOrigin = "https://buildzync-contractor.pages.dev";
    private const string AdminOrigin = "https://buildzync-admin.pages.dev";

    private sealed class CaptureSink : IOtpNotificationSink, IAdminMfaChallengeDispatcher
    {
        public Dictionary<string, string> OtpByEmail { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> InviteUrlByEmail { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> AdminMfaByChallenge { get; } = new(StringComparer.Ordinal);

        public Task DeliverRegistrationOtpAsync(
            string email, string fullName, string code, DateTimeOffset expiresAt, CancellationToken cancellationToken = default)
        {
            OtpByEmail[email] = code;
            return Task.CompletedTask;
        }

        public Task DeliverStaffInvitationAsync(
            string email, string fullName, string organisationName, string role, string activationUrl, DateTimeOffset expiresAt, CancellationToken cancellationToken = default)
        {
            InviteUrlByEmail[email] = activationUrl;
            return Task.CompletedTask;
        }

        public ValueTask DispatchAsync(AdminMfaChallengeDispatch dispatch, CancellationToken cancellationToken = default)
        {
            AdminMfaByChallenge[dispatch.ChallengeId] = dispatch.OneTimeCode;
            return ValueTask.CompletedTask;
        }
    }

    [LocalPostgresE2eFact]
    public async Task All_Four_Roles_Live_Dataflow_Up_To_Active_Project_Passes()
    {
        var connection = EndToEndPostgresApiTests.RequireApprovedE2eConnection();
        using var rsa = RSA.Create(3072);
        var keyPem = rsa.ExportPkcs8PrivateKeyPem();
        var capture = new CaptureSink();

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", connection);
            builder.UseSetting(SyntheticFixtureEnvironment.EnableConfigKey, "false");
            builder.UseSetting("BuildZync:Storage:R2:Enabled", "false");
            // Intentionally test ALLOWED_ORIGINS fallback (just like Render Production!)
            builder.UseSetting("ALLOWED_ORIGINS", $"{ContractorOrigin},{AdminOrigin}");
            builder.UseSetting("BuildZync:ContractorWebOrigin", ContractorOrigin);
            builder.ConfigureServices(services =>
            {
                var devKeys = new DevelopmentUserSecretsSigningKeyProvider(keyPem);
                var devGate = new DevelopmentConfiguredSessionIssuanceGate(true);
                services.RemoveAll<IBuildZyncSigningKeyProvider>();
                services.RemoveAll<ISessionIssuanceGate>();
                services.RemoveAll<BuildZyncAccessTokenIssuer>();
                services.RemoveAll<IOtpNotificationSink>();
                services.RemoveAll<IAdminMfaChallengeDispatcher>();
                services.AddSingleton<IBuildZyncSigningKeyProvider>(devKeys);
                services.AddSingleton<ISessionIssuanceGate>(devGate);
                services.AddSingleton(new BuildZyncAccessTokenIssuer(Issuer, devKeys, devGate));
                services.AddSingleton<IOtpNotificationSink>(capture);
                services.AddSingleton<IAdminMfaChallengeDispatcher>(capture);
                services.AddBuildZyncJwtBearerAuthentication(Issuer, devKeys);
            });
        });

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var now = DateTimeOffset.UtcNow;
        var hasher = new Pbkdf2ContractorPasswordHasher();
        var adminEmail = $"e2e-admin-{suffix}@buildzync.test";
        var pmEmail = $"e2e-pm-{suffix}@buildzync.test";
        var ownerEmail = $"e2e-owner-{suffix}@buildzync.test";
        var supEmail = $"e2e-sup-{suffix}@buildzync.test";
        var adminId = $"usr_e2e_adm_{suffix}";

        // Seed only the Platform Admin account (since Admins cannot self-register by design)
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            await db.Database.MigrateAsync();
            db.Users.Add(new User
            {
                Id = adminId,
                FullName = "E2E Governance Admin",
                Email = adminEmail,
                Phone = "+94770001234",
                PasswordHash = hasher.HashPassword("AdminStrong#2026!"),
                AccountCategory = AccountCategories.PlatformAdmin,
                AccountState = AccountStates.Active,
                MfaEnabled = true,
                RegisteredAt = now.AddDays(-5),
                TokenVersion = 1
            });
            await db.SaveChangesAsync();
        }

        var failures = new List<string>();

        // =========================================================================
        // STEP 1: PLATFORM ADMIN REAL LOGIN + MFA + CSRF CHECK
        // =========================================================================
        using var adminClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost/"),
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        adminClient.DefaultRequestHeaders.TryAddWithoutValidation("Origin", AdminOrigin);

        var adminCsrfRes = await adminClient.GetAsync("/v1/auth/session/csrf");
        if (adminCsrfRes.StatusCode != HttpStatusCode.OK)
        {
            failures.Add($"[BUG:CSRF_ADMIN] Admin CSRF bootstrap failed with HTTP {(int)adminCsrfRes.StatusCode}: {await adminCsrfRes.Content.ReadAsStringAsync()}");
        }

        var adminSignInRes = await adminClient.PostAsJsonAsync("/v1/auth/admin/sign-in",
            new ContractorSignInRequest(adminEmail, "AdminStrong#2026!", "AngularAdmin"));
        Assert.Equal(HttpStatusCode.OK, adminSignInRes.StatusCode);
        var adminChallengeId = (await ReadJsonAsync(adminSignInRes)).GetProperty("challengeId").GetString()!;
        Assert.True(capture.OtpByEmail.TryGetValue(adminEmail, out var adminMfaCode) ||
                    capture.AdminMfaByChallenge.TryGetValue(adminChallengeId, out adminMfaCode),
            "Admin MFA code was not dispatched.");

        var adminMfaRes = await adminClient.PostAsJsonAsync("/v1/auth/admin/mfa/verify",
            new ContractorVerifyOtpRequest(ChallengeId: adminChallengeId, Code: adminMfaCode, ClientPlatform: "AngularAdmin"));
        Assert.Equal(HttpStatusCode.OK, adminMfaRes.StatusCode);
        var adminJwt = (await ReadJsonAsync(adminMfaRes)).GetProperty("accessToken").GetString()!;
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
        output.WriteLine("[PASS] Step 1: Platform Admin signed in with real MFA + CSRF bootstrap");

        // =========================================================================
        // STEP 2: CONTRACTOR PM REGISTER -> OTP -> LOGIN -> VERIFICATION -> ADMIN APPROVE
        // =========================================================================
        using var pmClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost/"),
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        pmClient.DefaultRequestHeaders.TryAddWithoutValidation("Origin", ContractorOrigin);

        var pmCsrfRes = await pmClient.GetAsync("/v1/auth/session/csrf");
        if (pmCsrfRes.StatusCode != HttpStatusCode.OK)
        {
            failures.Add($"[BUG:CSRF_CONTRACTOR] Contractor CSRF bootstrap failed with HTTP {(int)pmCsrfRes.StatusCode}: {await pmCsrfRes.Content.ReadAsStringAsync()}");
        }

        var pmRegRes = await pmClient.PostAsJsonAsync("/v1/auth/contractor/register", new ContractorRegisterRequest(
            "Kasun Perera PM",
            pmEmail,
            "+94771234567",
            $"E2E Lanka Builders {suffix} Pvt Ltd",
            "Colombo",
            "PmStrong#2026!",
            TradingName: $"E2E Builders {suffix}",
            BusinessRegNo: $"BRN-E2E-{suffix}",
            CidaGrade: "C3",
            HeadOfficeAddress: "12 Galle Road, Colombo 03"));
        Assert.Equal(HttpStatusCode.Created, pmRegRes.StatusCode);
        var pmRegJson = await ReadJsonAsync(pmRegRes);
        var orgId = pmRegJson.GetProperty("organisationId").GetString()!;

        var pmOtp = capture.OtpByEmail[pmEmail];
        var pmVerifyRes = await pmClient.PostAsJsonAsync("/v1/auth/mfa/verify",
            new ContractorVerifyOtpRequest(Email: pmEmail, Code: pmOtp, ClientPlatform: "AngularContractor"));
        Assert.Equal(HttpStatusCode.OK, pmVerifyRes.StatusCode);

        var pmSignInRes = await pmClient.PostAsJsonAsync("/v1/auth/sign-in",
            new ContractorSignInRequest(pmEmail, "PmStrong#2026!", "AngularContractor"));
        Assert.Equal(HttpStatusCode.OK, pmSignInRes.StatusCode);
        var pmSignInJson = await ReadJsonAsync(pmSignInRes);
        var pmJwt = ExtractAccessToken(pmSignInJson);
        pmClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pmJwt);

        // Submit business verification docs
        var verSubRes = await pmClient.PostAsJsonAsync("/v1/contractor/company/verification", new
        {
            cidaDocUrl = "https://r2.buildzync.test/cida-e2e.pdf",
            brnDocUrl = "https://r2.buildzync.test/brn-e2e.pdf",
            taxClearanceUrl = "https://r2.buildzync.test/tax-e2e.pdf"
        });
        Assert.True(verSubRes.IsSuccessStatusCode, $"Verification submit failed: {verSubRes.StatusCode}");
        var verId = (await ReadJsonAsync(verSubRes)).GetProperty("id").GetString()!;

        // Admin approves all 4 checklist items + approves verification
        var admRowVer = 1;
        foreach (var code in new[] { "CHK-BRN", "CHK-CIDA", "CHK-TAX", "CHK-ID" })
        {
            using var chkReq = new HttpRequestMessage(HttpMethod.Patch, $"/v1/admin/verification-submissions/{verId}/checklist");
            chkReq.Headers.TryAddWithoutValidation("If-Match", $"\"{admRowVer}\"");
            chkReq.Content = JsonContent.Create(new { code, @checked = true, notes = "Verified in E2E", expectedRowVersion = admRowVer });
            using var chkResp = await adminClient.SendAsync(chkReq);
            Assert.Equal(HttpStatusCode.OK, chkResp.StatusCode);
            admRowVer++;
        }
        using (var decReq = new HttpRequestMessage(HttpMethod.Post, $"/v1/admin/verification-submissions/{verId}/decision"))
        {
            decReq.Headers.TryAddWithoutValidation("If-Match", $"\"{admRowVer}\"");
            decReq.Content = JsonContent.Create(new { decision = "Verified", reason = "E2E approved", expectedRowVersion = admRowVer });
            using var decResp = await adminClient.SendAsync(decReq);
            Assert.Equal(HttpStatusCode.OK, decResp.StatusCode);
        }

        // Verify Contractor appears in Public Directory immediately
        var pubDirRes = await factory.CreateClient().GetAsync("/v1/public/contractors");
        Assert.Equal(HttpStatusCode.OK, pubDirRes.StatusCode);
        var pubDirJson = await ReadJsonAsync(pubDirRes);
        Assert.Contains(pubDirJson.GetProperty("items").EnumerateArray(),
            x => x.GetProperty("organisationId").GetString() == orgId);
        output.WriteLine("[PASS] Step 2: Contractor PM registered, verified by Admin, visible in Public Directory");

        // =========================================================================
        // STEP 3: PROJECT OWNER (FLUTTER) REGISTER -> OTP -> SIGN-IN -> DRAFT -> DIRECT TENDER
        // =========================================================================
        using var ownerClient = factory.CreateClient();
        var ownerRegRes = await ownerClient.PostAsJsonAsync("/v1/auth/owner/register", new OwnerRegisterRequest(
            "Saranjan Owner E2E",
            ownerEmail,
            "OwnerStrong#2026!",
            "+94779876543",
            "Colombo",
            "en"));
        Assert.Equal(HttpStatusCode.Created, ownerRegRes.StatusCode);

        var ownerOtp = capture.OtpByEmail[ownerEmail];
        var ownerOtpRes = await ownerClient.PostAsJsonAsync("/v1/auth/mfa/verify",
            new ContractorVerifyOtpRequest(Email: ownerEmail, Code: ownerOtp, ClientPlatform: "FlutterOwner"));
        Assert.Equal(HttpStatusCode.OK, ownerOtpRes.StatusCode);

        var ownerLoginRes = await ownerClient.PostAsJsonAsync("/v1/auth/sign-in",
            new ContractorSignInRequest(ownerEmail, "OwnerStrong#2026!", "FlutterOwner"));
        Assert.Equal(HttpStatusCode.OK, ownerLoginRes.StatusCode);
        var ownerJwt = (await ReadJsonAsync(ownerLoginRes)).GetProperty("accessToken").GetString()!;
        ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerJwt);

        // Create Draft & send Direct Quotation request (exact Flutter payload)
        var createProjRes = await ownerClient.PostAsJsonAsync("/v1/owner/projects", new OwnerProjectWriteRequest
        {
            Title = $"E2E Colombo Villa {suffix}",
            District = "Colombo",
            Location = "42 Horton Place, Colombo 07",
            ProjectType = "Villa"
        });
        Assert.Equal(HttpStatusCode.Created, createProjRes.StatusCode);
        var projectId = (await ReadJsonAsync(createProjRes)).GetProperty("projectId").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PostAsJsonAsync($"/v1/owner/projects/{projectId}/mark-tender-ready", new { })).StatusCode);

        var dispatchRes = await ownerClient.PostAsJsonAsync($"/v1/owner/projects/{projectId}/tenders", new
        {
            mode = "DirectQuotation",
            contractorOrgIds = new[] { orgId },
            discloseBudget = false,
            submissionDeadline = DateOnly.FromDateTime(now.UtcDateTime.AddDays(14)).ToString("yyyy-MM-dd")
        });
        Assert.Equal(HttpStatusCode.Created, dispatchRes.StatusCode);
        var dispatchJson = await ReadJsonAsync(dispatchRes);
        var tenderRoundId = dispatchJson.GetProperty("tenderRoundId").GetString()!;
        var invId = dispatchJson.GetProperty("invitations")[0].GetProperty("invitationId").GetString()!;

        // Verify Owner GET /v1/owner/tenders immediately reflects DirectQuotation
        var ownerTendersJson = await ReadJsonAsync(await ownerClient.GetAsync("/v1/owner/tenders"));
        Assert.Contains(ownerTendersJson.GetProperty("items").EnumerateArray(),
            t => t.GetProperty("projectId").GetString() == projectId &&
                 string.Equals(t.GetProperty("mode").GetString(), "DirectQuotation", StringComparison.OrdinalIgnoreCase));
        output.WriteLine("[PASS] Step 3: Project Owner created Draft & dispatched Direct Quotation");

        // =========================================================================
        // STEP 4: CONTRACTOR PM INBOX -> ACCEPT -> BOQ QUOTATION V1 CREATE/PATCH/SUBMIT
        // =========================================================================
        var inboxJson = await ReadJsonAsync(await pmClient.GetAsync("/v1/contractor/tenders/inbox"));
        Assert.Contains(inboxJson.GetProperty("items").EnumerateArray(),
            t => t.GetProperty("invitationId").GetString() == invId);

        Assert.Equal(HttpStatusCode.OK, (await pmClient.PostAsync($"/v1/contractor/tenders/{invId}/accept", null)).StatusCode);

        // Exact Angular quotations.service.ts payload (NO estimatedDurationDays!)
        var angularQuotePayload = new
        {
            proposedDurationMonths = 10,
            paymentTermsText = "{\"inclusions\":[\"CIDA Supervision\",\"Soil Test\"],\"exclusions\":[\"Furniture\"]}",
            validityDays = 30,
            proposedStartDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(15)).ToString("yyyy-MM-dd"),
            estimatedCompletionDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(315)).ToString("yyyy-MM-dd"),
            boqLines = new[]
            {
                new { itemCode = "01", description = "Foundation & Substructure", unit = "LS", quantity = "1", rateMinorUnits = "450000000", amountMinorUnits = "450000000", sortOrder = 1 },
                new { itemCode = "02", description = "Superstructure & Roof", unit = "LS", quantity = "1", rateMinorUnits = "800000000", amountMinorUnits = "800000000", sortOrder = 2 }
            }
        };
        var createQuoteRes = await pmClient.PostAsJsonAsync($"/v1/contractor/tenders/{invId}/quotes", angularQuotePayload);
        Assert.Equal(HttpStatusCode.Created, createQuoteRes.StatusCode);
        var quoteId = (await ReadJsonAsync(createQuoteRes)).GetProperty("quotationId").GetString()!;
        var quoteEtag = createQuoteRes.Headers.ETag?.ToString() ?? "\"1\"";

        using (var subReq = new HttpRequestMessage(HttpMethod.Post, $"/v1/contractor/quotations/{quoteId}/submit"))
        {
            subReq.Headers.TryAddWithoutValidation("If-Match", quoteEtag);
            subReq.Content = JsonContent.Create(new { expectedScopeVersion = 1 });
            using var subResp = await pmClient.SendAsync(subReq);
            Assert.Equal(HttpStatusCode.OK, subResp.StatusCode);
        }

        // Verify Owner immediately sees submitted Quotation v1 in /quotes AND /quotations/{id}
        var ownerQuotesJson = await ReadJsonAsync(await ownerClient.GetAsync($"/v1/owner/projects/{projectId}/quotes"));
        var bids = ownerQuotesJson.TryGetProperty("bids", out var bProp) ? bProp : ownerQuotesJson.GetProperty("items");
        Assert.Contains(bids.EnumerateArray(),
            b => (b.TryGetProperty("quotationId", out var q1) ? q1.GetString() : b.GetProperty("id").GetString()) == quoteId);

        var quoteDetailRes = await ownerClient.GetAsync($"/v1/owner/quotations/{quoteId}");
        Assert.Equal(HttpStatusCode.OK, quoteDetailRes.StatusCode);
        output.WriteLine("[PASS] Step 4: Contractor PM submitted BOQ Quotation v1; Owner sees it live");

        // =========================================================================
        // STEP 5: PO AWARDS QUOTATION -> DUAL AGREEMENT CONFIRMATION -> ACTIVE PROJECT
        // =========================================================================
        // Exact Flutter AgreementRepositoryImpl.selectQuotationForAward payload
        var selectRes = await ownerClient.PostAsJsonAsync(
            $"/v1/owner/projects/{projectId}/tenders/{tenderRoundId}/quotes/{quoteId}/select",
            new { quotationVersion = 1 });
        Assert.Equal(HttpStatusCode.Created, selectRes.StatusCode);
        var agrJson = await ReadJsonAsync(selectRes);
        var agrId = agrJson.GetProperty("agreementId").GetString()!;
        var agrVer = agrJson.GetProperty("version").GetInt32();
        Assert.False(agrJson.GetProperty("isActivated").GetBoolean());

        // Contractor fetches Agreement via tender inbox
        var pmAgrRes = await pmClient.GetAsync($"/v1/contractor/tenders/{invId}/agreement");
        Assert.Equal(HttpStatusCode.OK, pmAgrRes.StatusCode);
        var pmAgrJson = await ReadJsonAsync(pmAgrRes);
        Assert.Equal(agrId, pmAgrJson.GetProperty("agreementId").GetString());
        Assert.False(pmAgrJson.GetProperty("ownerConfirmed").GetBoolean());
        Assert.True(pmAgrJson.GetProperty("unlockedSiteAddress").ValueKind == JsonValueKind.Null);

        // Owner signs using EXACT Flutter payload (expectedVersion + confirmedRevision, NO expectedRowVersion!)
        var ownerSignRes = await ownerClient.PostAsJsonAsync($"/v1/owner/agreements/{agrId}/sign", new
        {
            expectedVersion = agrVer,
            confirmedRevision = agrVer,
            timestamp = DateTime.UtcNow.ToString("O")
        });
        Assert.Equal(HttpStatusCode.OK, ownerSignRes.StatusCode);
        var ownerSignJson = await ReadJsonAsync(ownerSignRes);
        Assert.True(ownerSignJson.GetProperty("ownerConfirmed").GetBoolean());
        Assert.False(ownerSignJson.GetProperty("isActivated").GetBoolean());

        // Contractor reloads agreement and sees ownerConfirmed=true
        var pmAgrReload = await ReadJsonAsync(await pmClient.GetAsync($"/v1/contractor/tenders/{invId}/agreement"));
        Assert.True(pmAgrReload.GetProperty("ownerConfirmed").GetBoolean());

        // Contractor signs using EXACT Angular agreements.service.ts payload (NO expectedRowVersion!)
        var pmSignRes = await pmClient.PostAsJsonAsync($"/v1/contractor/agreements/{agrId}/sign", new
        {
            agreementId = agrId,
            expectedVersion = agrVer,
            signatoryName = "Kasun Perera PM",
            acknowledgedTerms = true,
            timestamp = DateTime.UtcNow.ToString("O")
        });
        Assert.Equal(HttpStatusCode.OK, pmSignRes.StatusCode);
        var pmSignJson = await ReadJsonAsync(pmSignRes);
        Assert.True(pmSignJson.GetProperty("isActivated").GetBoolean(), "Project did not activate on mutual agreement sign!");
        Assert.True(pmSignJson.GetProperty("isProjectActivated").GetBoolean());
        Assert.Equal("42 Horton Place, Colombo 07", pmSignJson.GetProperty("unlockedSiteAddress").GetString());
        output.WriteLine("[PASS] Step 5: Dual Agreement Confirmation activated project & unlocked site address");

        // =========================================================================
        // STEP 6: ACTIVE PROJECT VISIBILITY ACROSS PO, CONTRACTOR PM, AND ADMIN
        // =========================================================================
        // 6a. Owner /v1/owner/projects & /workspace (check exact Flutter case expectations!)
        var ownerProjectsJson = await ReadJsonAsync(await ownerClient.GetAsync("/v1/owner/projects"));
        var ownerProj = ownerProjectsJson.GetProperty("items").EnumerateArray()
            .FirstOrDefault(p => p.GetProperty("id").GetString() == projectId);
        if (ownerProj.ValueKind != JsonValueKind.Object)
        {
            failures.Add("[BUG:OWNER_PROJECTS] Activated project missing from GET /v1/owner/projects");
        }
        else
        {
            var ownerProjStatus = ownerProj.GetProperty("status").GetString()!;
            if (ownerProjStatus != "ACTIVE")
            {
                failures.Add($"[BUG:OWNER_STATUS_CASING] GET /v1/owner/projects returned status='{ownerProjStatus}', whereas Flutter MyProjectsScreen/HomeScreen filter expects 'ACTIVE'!");
            }
        }

        var ownerWorkspaceRes = await ownerClient.GetAsync($"/v1/owner/projects/{projectId}/workspace");
        if (ownerWorkspaceRes.StatusCode != HttpStatusCode.OK)
        {
            failures.Add($"[BUG:OWNER_WORKSPACE] GET /v1/owner/projects/{projectId}/workspace returned HTTP {(int)ownerWorkspaceRes.StatusCode}");
        }

        // 6b. Contractor Dashboard MUST include newly activated project!
        var pmDashJson = await ReadJsonAsync(await pmClient.GetAsync("/v1/contractor/dashboard"));
        var dashProjects = pmDashJson.GetProperty("projects").EnumerateArray().ToList();
        if (!dashProjects.Any(p => p.GetProperty("id").GetString() == projectId))
        {
            failures.Add($"[BUG:CONTRACTOR_DASHBOARD_ACTIVE] Newly activated project {projectId} is MISSING from GET /v1/contractor/dashboard! (projects.Count={dashProjects.Count})");
        }

        // 6c. Contractor Projects Portfolio MUST return ACTIVE status!
        var pmProjsJson = await ReadJsonAsync(await pmClient.GetAsync("/v1/contractor/projects"));
        var pmProj = pmProjsJson.GetProperty("items").EnumerateArray()
            .FirstOrDefault(p => p.GetProperty("id").GetString() == projectId);
        if (pmProj.ValueKind != JsonValueKind.Object)
        {
            failures.Add("[BUG:CONTRACTOR_PROJECTS] Activated project missing from GET /v1/contractor/projects");
        }
        else if (pmProj.GetProperty("status").GetString() != "ACTIVE")
        {
            failures.Add($"[BUG:CONTRACTOR_PORTFOLIO_CASING] GET /v1/contractor/projects returned status='{pmProj.GetProperty("status").GetString()}', whereas ProjectsPortfolioComponent filters for 'ACTIVE'!");
        }

        // 6d. Admin Projects Oversight MUST show the project as Active!
        var admProjsJson = await ReadJsonAsync(await adminClient.GetAsync("/v1/admin/projects?page=1&pageSize=25"));
        var admItems = admProjsJson.TryGetProperty("pageResult", out var prProp)
            ? prProp.GetProperty("items")
            : admProjsJson.GetProperty("items");
        var admProj = admItems.EnumerateArray()
            .FirstOrDefault(p => (p.TryGetProperty("projectId", out var pid) ? pid.GetString() : p.GetProperty("id").GetString()) == projectId);
        if (admProj.ValueKind != JsonValueKind.Object)
        {
            failures.Add("[BUG:ADMIN_PROJECTS] Activated project missing from GET /v1/admin/projects?page=1&pageSize=25");
        }
        else if (!string.Equals(admProj.GetProperty("lifecycleStatus").GetString(), "Active", StringComparison.OrdinalIgnoreCase))
        {
            failures.Add($"[BUG:ADMIN_PROJECT_STATUS] Admin Projects Oversight expected lifecycleStatus='Active', got '{admProj.GetProperty("lifecycleStatus").GetString()}'");
        }
        output.WriteLine("[INFO] Step 6 completed (checking visibility across Owner, Contractor PM, Admin)");

        // =========================================================================
        // STEP 7: SITE SUPERVISOR INVITE -> ACTIVATE -> LOGIN -> ASSIGNED ACTIVE PROJECT
        // =========================================================================
        var staffDirBefore = await ReadJsonAsync(await pmClient.GetAsync("/v1/contractor/supervisors"));
        if (!staffDirBefore.GetProperty("assignableProjects").EnumerateArray().Any(p => p.GetProperty("id").GetString() == projectId))
        {
            failures.Add("[BUG:ASSIGNABLE_PROJECTS] Newly activated project missing from GET /v1/contractor/supervisors assignableProjects");
        }

        var inviteRes = await pmClient.PostAsJsonAsync("/v1/contractor/supervisors/invite", new
        {
            fullName = "Ruwan Site Supervisor",
            email = supEmail,
            phoneNumber = "+94775556666",
            role = "SiteSupervisor",
            assignedProjectIds = new[] { projectId }
        });
        Assert.Equal(HttpStatusCode.OK, inviteRes.StatusCode);
        Assert.True(capture.InviteUrlByEmail.TryGetValue(supEmail, out var inviteUrl),
            "Site Supervisor invitation email was not dispatched.");
        var inviteToken = inviteUrl[(inviteUrl.LastIndexOf('/') + 1)..];

        // Supervisor looks up invitation token -> MUST see assignedProjectIds!
        using var supClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost/"),
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        supClient.DefaultRequestHeaders.TryAddWithoutValidation("Origin", ContractorOrigin);

        var lookupRes = await supClient.GetAsync($"/v1/auth/supervisor-invitations/{Uri.EscapeDataString(inviteToken)}");
        Assert.Equal(HttpStatusCode.OK, lookupRes.StatusCode);
        var lookupJson = await ReadJsonAsync(lookupRes);
        var lookupProjects = lookupJson.GetProperty("assignedProjectIds").EnumerateArray().Select(x => x.GetString()).ToList();
        if (!lookupProjects.Contains(projectId))
        {
            failures.Add($"[BUG:SUPERVISOR_INVITE_LOOKUP] GET /v1/auth/supervisor-invitations/{{token}} dropped assignedProjectIds! Expected [{projectId}], got [{string.Join(",", lookupProjects)}]");
        }

        // Supervisor accepts invitation & sets password
        var acceptRes = await supClient.PostAsJsonAsync("/v1/auth/supervisor-invitations/accept", new
        {
            token = inviteToken,
            fullName = "Ruwan Site Supervisor",
            phone = "+94775556666",
            password = "SupStrong#2026!",
            clientPlatform = "AngularContractor"
        });
        Assert.Equal(HttpStatusCode.OK, acceptRes.StatusCode);

        // Supervisor logs in cleanly with email + password
        var supLoginRes = await supClient.PostAsJsonAsync("/v1/auth/sign-in",
            new ContractorSignInRequest(supEmail, "SupStrong#2026!", "AngularContractor"));
        Assert.Equal(HttpStatusCode.OK, supLoginRes.StatusCode);
        var supLoginJson = await ReadJsonAsync(supLoginRes);
        var supJwt = ExtractAccessToken(supLoginJson);
        supClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", supJwt);

        // Supervisor /v1/auth/me MUST include assignedProjectIds!
        var supMeJson = await ReadJsonAsync(await supClient.GetAsync("/v1/auth/me"));
        var meProjects = supMeJson.GetProperty("assignedProjectIds").EnumerateArray().Select(x => x.GetString()).ToList();
        if (!meProjects.Contains(projectId))
        {
            failures.Add($"[BUG:SUPERVISOR_ME] Supervisor /v1/auth/me missing assigned project {projectId}! Got [{string.Join(",", meProjects)}]");
        }

        // Supervisor GET /v1/contractor/projects & /dashboard & /supervisor/projects/{id}/operations
        var supProjsJson = await ReadJsonAsync(await supClient.GetAsync("/v1/contractor/projects"));
        if (!supProjsJson.GetProperty("items").EnumerateArray().Any(p => p.GetProperty("id").GetString() == projectId))
        {
            failures.Add($"[BUG:SUPERVISOR_PROJECTS] Supervisor cannot see assigned Active Project {projectId} in GET /v1/contractor/projects!");
        }

        var supDashJson = await ReadJsonAsync(await supClient.GetAsync("/v1/contractor/dashboard"));
        if (!supDashJson.GetProperty("projects").EnumerateArray().Any(p => p.GetProperty("id").GetString() == projectId))
        {
            failures.Add($"[BUG:SUPERVISOR_DASHBOARD] Supervisor cannot see assigned Active Project {projectId} in GET /v1/contractor/dashboard!");
        }

        var supOpsRes = await supClient.GetAsync($"/v1/supervisor/projects/{projectId}/operations");
        if (supOpsRes.StatusCode != HttpStatusCode.OK)
        {
            failures.Add($"[BUG:SUPERVISOR_OPS] GET /v1/supervisor/projects/{projectId}/operations returned HTTP {(int)supOpsRes.StatusCode}");
        }

        // Role isolation: Site Supervisor MUST NOT access PM-only tender inbox or staff management!
        var supTendersRes = await supClient.GetAsync("/v1/contractor/tenders/inbox");
        if (supTendersRes.StatusCode != HttpStatusCode.Forbidden)
        {
            failures.Add($"[BUG:SUPERVISOR_ISOLATION_TENDERS] Expected 403 on /v1/contractor/tenders/inbox, got HTTP {(int)supTendersRes.StatusCode}");
        }
        var supStaffRes = await supClient.GetAsync("/v1/contractor/supervisors");
        if (supStaffRes.StatusCode != HttpStatusCode.Forbidden)
        {
            failures.Add($"[BUG:SUPERVISOR_ISOLATION_STAFF] Expected 403 on /v1/contractor/supervisors, got HTTP {(int)supStaffRes.StatusCode}");
        }

        Assert.True(failures.Count == 0,
            $"4-Role E2E detected {failures.Count} failure(s):\n - " + string.Join("\n - ", failures));
        output.WriteLine("[PASS] ALL 7 STEPS & ALL 4 ROLES PASSED 100%!");
    }

    private static string ExtractAccessToken(JsonElement json)
    {
        if (json.TryGetProperty("accessToken", out var top) && top.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(top.GetString()))
        {
            return top.GetString()!;
        }
        if (json.TryGetProperty("session", out var sess) && sess.TryGetProperty("accessToken", out var nested) && nested.ValueKind == JsonValueKind.String)
        {
            return nested.GetString()!;
        }
        throw new InvalidOperationException($"No accessToken found in response: {json.GetRawText()}");
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var raw = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(raw);
        return doc.RootElement.Clone();
    }
}
