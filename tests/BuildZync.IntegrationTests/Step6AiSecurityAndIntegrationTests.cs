using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BuildZync.IntegrationTests;

public sealed class Step6AiSecurityAndIntegrationTests
{
    private const string ModelOnlyConnection =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public async Task Ai_endpoints_enforce_project_assignment_channel_isolation_and_fail_closed_synthetic_guard()
    {
        var dbName = "step6_ai_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName);
        await SeedAiSecurityScenarioAsync(factory.Services);

        var ownerAToken = await IssueSessionAsync(factory.Services, "usr_s6_owner_a", AccountCategories.ProjectOwner, mfaVerified: false);
        var pmAToken = await IssueSessionAsync(factory.Services, "usr_s6_pm_a", AccountCategories.ContractorPm, mfaVerified: false);
        var pmBToken = await IssueSessionAsync(factory.Services, "usr_s6_pm_b", AccountCategories.ContractorPm, mfaVerified: false);
        var supAssignedToken = await IssueSessionAsync(factory.Services, "usr_s6_sup_assigned", AccountCategories.SiteSupervisor, mfaVerified: false);
        var supUnassignedToken = await IssueSessionAsync(factory.Services, "usr_s6_sup_unassigned", AccountCategories.SiteSupervisor, mfaVerified: false);
        var adminToken = await IssueSessionAsync(factory.Services, "usr_s6_admin", AccountCategories.PlatformAdmin, mfaVerified: true);

        using var client = factory.CreateClient();

        // 1. Fail-closed: synthetic fixture ID does NOT bypass DB when EnableSyntheticFixtures is false -> 404
        using var synthResp = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/supervisor/projects/proj-active-001/ai/daily-log-transcribe",
            supAssignedToken,
            new { voiceTranscript = "Test synthetic fallback", inputLocale = "en", consentRecorded = true });
        Assert.Equal(HttpStatusCode.NotFound, synthResp.StatusCode);

        // 2. Same-org unassigned supervisor CANNOT draft voice log on Project A -> 403 Forbidden
        using var unassignedVoice = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/supervisor/projects/prj_s6_a/ai/daily-log-transcribe",
            supUnassignedToken,
            new { voiceTranscript = "Concrete poured on slab", inputLocale = "en", consentRecorded = true });
        Assert.Equal(HttpStatusCode.Forbidden, unassignedVoice.StatusCode);

        // Assigned supervisor CAN draft voice log on Project A (advisory draft, never auto-submitted)
        using var assignedVoice = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/supervisor/projects/prj_s6_a/ai/daily-log-transcribe",
            supAssignedToken,
            new { voiceTranscript = "இன்று 8 தூண்கள் கான்கிரீட் போடப்பட்டது. 12 பேர் வேலை செய்தனர்.", inputLocale = "தமிழ்", consentRecorded = true });
        Assert.Equal(HttpStatusCode.OK, assignedVoice.StatusCode);
        using (var vDoc = JsonDocument.Parse(await assignedVoice.Content.ReadAsStringAsync()))
        {
            Assert.False(vDoc.RootElement.GetProperty("autoSubmitted").GetBoolean());
            Assert.True(vDoc.RootElement.GetProperty("humanReviewRequired").GetBoolean());
        }

        // 3. Cross-project message IDOR: PM of Project A trying to translate Project B secret message -> 403 Forbidden
        using var crossProjTranslate = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/projects/prj_s6_a/chat/translate",
            pmAToken,
            new { messageId = "msg_s6_b_secret", targetLocale = "en" });
        Assert.Equal(HttpStatusCode.Forbidden, crossProjTranslate.StatusCode);

        // Cross-tenant access to Project B formalize -> 403 Forbidden
        using var crossProjFormalize = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/projects/prj_s6_b/chat/formalize",
            pmAToken,
            new { draftText = "Should fail for org A", targetLocale = "en" });
        Assert.Equal(HttpStatusCode.Forbidden, crossProjFormalize.StatusCode);

        // 4. SEC-02: Owner of Project A trying to translate InternalTeam message of Project A -> 403 Forbidden
        using var ownerInternalLeak = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/owner/projects/prj_s6_a/chat/translate",
            ownerAToken,
            new { messageId = "msg_s6_a_internal", targetLocale = "en" });
        Assert.Equal(HttpStatusCode.Forbidden, ownerInternalLeak.StatusCode);

        // SiteSupervisor CANNOT translate or formalize OwnerContractor message -> 403 Forbidden
        using var supOwnerChannel = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/projects/prj_s6_a/chat/threads/thr_s6_a_owner/ai/translate",
            supAssignedToken,
            new { messageId = "msg_s6_a_owner", targetLocale = "ta" });
        Assert.Equal(HttpStatusCode.Forbidden, supOwnerChannel.StatusCode);

        // Platform Admin CANNOT access tenant chat translate or formalize -> 403 Forbidden
        using var adminChatBlock = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/projects/prj_s6_a/chat/translate",
            adminToken,
            new { messageId = "msg_s6_a_owner", targetLocale = "en" });
        Assert.Equal(HttpStatusCode.Forbidden, adminChatBlock.StatusCode);

        // 5. Authorized Owner CAN translate OwnerContractor message; PM A CAN formalize draft (never auto-sends)
        using var ownerValidTranslate = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/owner/projects/prj_s6_a/chat/translate",
            ownerAToken,
            new { messageId = "msg_s6_a_owner", targetLocale = "ta" });
        Assert.Equal(HttpStatusCode.OK, ownerValidTranslate.StatusCode);
        using (var tDoc = JsonDocument.Parse(await ownerValidTranslate.Content.ReadAsStringAsync()))
        {
            Assert.False(tDoc.RootElement.GetProperty("autoSent").GetBoolean());
            Assert.True(tDoc.RootElement.GetProperty("humanReviewRequired").GetBoolean());
            Assert.Equal("Ground slab poured cleanly today.", tDoc.RootElement.GetProperty("originalText").GetString());
        }

        using var pmFormalize = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/projects/prj_s6_a/chat/formalize",
            pmAToken,
            new { draftText = "tiles arrived at site today", targetLocale = "en" });
        Assert.Equal(HttpStatusCode.OK, pmFormalize.StatusCode);
        using (var fDoc = JsonDocument.Parse(await pmFormalize.Content.ReadAsStringAsync()))
        {
            Assert.False(fDoc.RootElement.GetProperty("autoSent").GetBoolean());
            Assert.False(string.IsNullOrWhiteSpace(fDoc.RootElement.GetProperty("formalizedText").GetString()));
        }

        // Cross-org PM B visual precheck on Project A -> 403 Forbidden
        using var crossVisual = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/contractor/projects/prj_s6_a/milestones/ms_s6_a/ai/visual-precheck",
            pmBToken,
            new { stageHint = "Columns" });
        Assert.Equal(HttpStatusCode.Forbidden, crossVisual.StatusCode);
    }

    private static async Task SeedAiSecurityScenarioAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();

        db.Organisations.AddRange(
            new Organisation
            {
                Id = "org_s6_a",
                OwnerPmUserId = "usr_s6_pm_a",
                LegalName = "Org A Builders",
                TradingName = "Org A Builders",
                BusinessRegNo = "BRN-601",
                LocationSummary = "Colombo",
                HeadOfficeAddress = "Colombo",
                ServiceCategories = ["Residential"],
                ServiceDistricts = ["Colombo"],
                CidaGrade = "C1",
                VerificationState = "Verified",
                AccountStatus = "Active",
                CreatedAt = Now
            },
            new Organisation
            {
                Id = "org_s6_b",
                OwnerPmUserId = "usr_s6_pm_b",
                LegalName = "Org B Builders",
                TradingName = "Org B Builders",
                BusinessRegNo = "BRN-602",
                LocationSummary = "Kandy",
                HeadOfficeAddress = "Kandy",
                ServiceCategories = ["Residential"],
                ServiceDistricts = ["Kandy"],
                CidaGrade = "C1",
                VerificationState = "Verified",
                AccountStatus = "Active",
                CreatedAt = Now
            });

        db.Users.AddRange(
            new User { Id = "usr_s6_admin", FullName = "Admin S6", Email = "adm6@test.lk", Phone = "+94776000001", PasswordHash = "x", AccountCategory = AccountCategories.PlatformAdmin, AccountState = AccountStates.Active, MfaEnabled = true, TokenVersion = 1, RegisteredAt = Now },
            new User { Id = "usr_s6_owner_a", FullName = "Owner A", Email = "owna6@test.lk", Phone = "+94776000002", PasswordHash = "x", AccountCategory = AccountCategories.ProjectOwner, AccountState = AccountStates.Active, TokenVersion = 1, RegisteredAt = Now },
            new User { Id = "usr_s6_owner_b", FullName = "Owner B", Email = "ownb6@test.lk", Phone = "+94776000003", PasswordHash = "x", AccountCategory = AccountCategories.ProjectOwner, AccountState = AccountStates.Active, TokenVersion = 1, RegisteredAt = Now },
            new User { Id = "usr_s6_pm_a", FullName = "PM A", Email = "pma6@test.lk", Phone = "+94776000004", PasswordHash = "x", AccountCategory = AccountCategories.ContractorPm, AccountState = AccountStates.Active, OrganisationId = "org_s6_a", TokenVersion = 1, RegisteredAt = Now },
            new User { Id = "usr_s6_pm_b", FullName = "PM B", Email = "pmb6@test.lk", Phone = "+94776000005", PasswordHash = "x", AccountCategory = AccountCategories.ContractorPm, AccountState = AccountStates.Active, OrganisationId = "org_s6_b", TokenVersion = 1, RegisteredAt = Now },
            new User { Id = "usr_s6_sup_assigned", FullName = "Sup Assigned", Email = "sup1_6@test.lk", Phone = "+94776000006", PasswordHash = "x", AccountCategory = AccountCategories.SiteSupervisor, AccountState = AccountStates.Active, OrganisationId = "org_s6_a", TokenVersion = 1, RegisteredAt = Now },
            new User { Id = "usr_s6_sup_unassigned", FullName = "Sup Unassigned", Email = "sup2_6@test.lk", Phone = "+94776000007", PasswordHash = "x", AccountCategory = AccountCategories.SiteSupervisor, AccountState = AccountStates.Active, OrganisationId = "org_s6_a", TokenVersion = 1, RegisteredAt = Now });

        db.Projects.AddRange(
            new Project { Id = "prj_s6_a", ProjectCode = "PRJ-S6A", Title = "Project A", Location = "Colombo", District = "Colombo", ProjectType = "Villa", Status = "Active", OwnerUserId = "usr_s6_owner_a", AwardedContractorOrgId = "org_s6_a", ApprovedContractMinorUnits = 100_000_000L, CreatedAt = Now, UpdatedAt = Now },
            new Project { Id = "prj_s6_b", ProjectCode = "PRJ-S6B", Title = "Project B", Location = "Kandy", District = "Kandy", ProjectType = "Villa", Status = "Active", OwnerUserId = "usr_s6_owner_b", AwardedContractorOrgId = "org_s6_b", ApprovedContractMinorUnits = 100_000_000L, CreatedAt = Now, UpdatedAt = Now });

        db.Set<StaffAssignment>().Add(new StaffAssignment
        {
            Id = "sa_s6_assigned",
            ProjectId = "prj_s6_a",
            UserId = "usr_s6_sup_assigned",
            OrgId = "org_s6_a",
            AssignedRole = AccountCategories.SiteSupervisor,
            AssignedByUserId = "usr_s6_pm_a",
            IsActive = true,
            AssignedAt = Now
        });

        db.Set<WorkPackage>().Add(new WorkPackage
        {
            Id = "wp_s6_a",
            ProjectId = "prj_s6_a",
            Code = "WP-1",
            Title = "Substructure",
            DisplayOrder = 1,
            CreatedAt = Now
        });

        db.Set<Milestone>().Add(new Milestone
        {
            Id = "ms_s6_a",
            ProjectId = "prj_s6_a",
            WorkPackageId = "wp_s6_a",
            Title = "Foundation",
            SequenceOrder = 1,
            WeightPercentage = 20m,
            TargetDate = new DateOnly(2027, 2, 1),
            Status = "InProgress",
            CreatedAt = Now
        });

        db.Set<ProjectChatThread>().AddRange(
            new ProjectChatThread { Id = "thr_s6_a_owner", ProjectId = "prj_s6_a", ThreadKind = "OwnerContractor", Visibility = "OwnerContractor", CreatedByUserId = "usr_s6_pm_a", CreatedAt = Now },
            new ProjectChatThread { Id = "thr_s6_a_internal", ProjectId = "prj_s6_a", ThreadKind = "InternalTeam", Visibility = "InternalTeam", CreatedByUserId = "usr_s6_pm_a", CreatedAt = Now },
            new ProjectChatThread { Id = "thr_s6_b_owner", ProjectId = "prj_s6_b", ThreadKind = "OwnerContractor", Visibility = "OwnerContractor", CreatedByUserId = "usr_s6_pm_b", CreatedAt = Now });

        db.Set<ProjectChatMessage>().AddRange(
            new ProjectChatMessage { Id = "msg_s6_a_owner", ThreadId = "thr_s6_a_owner", ProjectId = "prj_s6_a", SenderUserId = "usr_s6_pm_a", BodyText = "Ground slab poured cleanly today.", SentAt = Now },
            new ProjectChatMessage { Id = "msg_s6_a_internal", ThreadId = "thr_s6_a_internal", ProjectId = "prj_s6_a", SenderUserId = "usr_s6_sup_assigned", BodyText = "Internal cost margin note: do not expose to owner.", SentAt = Now },
            new ProjectChatMessage { Id = "msg_s6_b_secret", ThreadId = "thr_s6_b_owner", ProjectId = "prj_s6_b", SenderUserId = "usr_s6_pm_b", BodyText = "Project B confidential schedule.", SentAt = Now });

        await db.SaveChangesAsync();
    }

    private static async Task<string> IssueSessionAsync(IServiceProvider services, string userId, string category, bool mfaVerified)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
        var familyId = "fam_" + userId + "_" + Guid.NewGuid().ToString("N")[..6];
        db.Set<AuthSession>().Add(new AuthSession
        {
            Id = "ses_" + familyId,
            UserId = userId,
            FamilyId = familyId,
            RefreshTokenHash = "h_" + familyId,
            UserTokenVersion = 1,
            MfaVerifiedAt = mfaVerified ? Now : null,
            CreatedAt = Now,
            ExpiresAt = Now.AddHours(4),
            FamilyExpiresAt = Now.AddHours(8),
            ClientLabel = "Step6Test"
        });
        await db.SaveChangesAsync();
        var issuer = scope.ServiceProvider.GetRequiredService<BuildZyncAccessTokenIssuer>();
        return issuer.Issue(new TrustedSessionIdentity(userId, category, AccountStates.Active, familyId, mfaVerified), Now).Value;
    }

    private static WebApplicationFactory<Program> CreateFactory(string dbName) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnection);
            builder.UseSetting("BuildZync:Session:Issuer", "https://step6.buildzync.test");
            builder.UseSetting("BuildZync:Session:UseDevelopmentKey", "true");
            builder.UseSetting("BuildZync:Session:AllowEphemeralSigningKeyForTests", "true");
            builder.UseSetting("BuildZync:Session:EnableIssuance", "true");

            builder.ConfigureServices(services =>
            {
                var efInMemoryProvider = new ServiceCollection().AddEntityFrameworkInMemoryDatabase().BuildServiceProvider();
                var dbOptions = new DbContextOptionsBuilder<BuildZyncDbContext>()
                    .UseInMemoryDatabase(dbName)
                    .UseInternalServiceProvider(efInMemoryProvider)
                    .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                    .Options;
                services.RemoveAll<DbContextOptions<BuildZyncDbContext>>();
                services.RemoveAll<BuildZyncDbContext>();
                for (var i = services.Count - 1; i >= 0; i--)
                {
                    if (services[i].ServiceType.FullName?.Contains("DbContextOptionsConfiguration", StringComparison.Ordinal) == true)
                        services.RemoveAt(i);
                }
                services.AddSingleton(dbOptions);
                services.AddScoped(sp => new BuildZyncDbContext(sp.GetRequiredService<DbContextOptions<BuildZyncDbContext>>()));
            });
        });

    private static Task<HttpResponseMessage> SendJsonAsync(HttpClient client, HttpMethod method, string url, string token, object body)
    {
        var req = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(req);
    }
}
