using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Procurement;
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

public sealed class Step5MobileAndAdminGovernanceTests
{
    private const string ModelOnlyConnection =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public async Task Admin_hold_resume_and_org_suspend_enforce_execution_blocks_and_session_revocation()
    {
        var dbName = "step5_gov_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName);
        await SeedGovernanceScenarioAsync(factory.Services);

        var adminToken = await IssueSessionAsync(factory.Services, "usr_s5_admin", AccountCategories.PlatformAdmin, mfaVerified: true);
        var pmToken = await IssueSessionAsync(factory.Services, "usr_s5_pm", AccountCategories.ContractorPm, mfaVerified: false);
        var ownerToken = await IssueSessionAsync(factory.Services, "usr_s5_owner", AccountCategories.ProjectOwner, mfaVerified: false);

        using var client = factory.CreateClient();

        // 1. Hold active project -> blocks contractor/owner writes (409 Conflict)
        using var holdRes = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/admin/projects/prj_s5_active/hold",
            adminToken,
            new { reason = "Safety inspection hold pending municipality clearance", expectedRowVersion = 1 });
        Assert.Equal(HttpStatusCode.OK, holdRes.StatusCode);
        using (var holdDoc = JsonDocument.Parse(await holdRes.Content.ReadAsStringAsync()))
        {
            Assert.Equal("OnHold", holdDoc.RootElement.GetProperty("lifecycleStatus").GetString());
        }

        using var blockedWrite = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/contractor/projects/prj_s5_active/milestones",
            pmToken,
            new { title = "Blocked While On Hold", weightPercentage = 10 });
        Assert.Equal(HttpStatusCode.Conflict, blockedWrite.StatusCode);

        using var blockedOwnerDecision = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/owner/projects/prj_s5_active/decisions/dec_s5/select",
            ownerToken,
            new { selectedOptionId = "opt_s5" });
        Assert.Equal(HttpStatusCode.Conflict, blockedOwnerDecision.StatusCode);

        // 2. Resume held project -> restores Active and re-enables execution writes
        using var resumeRes = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/admin/projects/prj_s5_active/resume",
            adminToken,
            new { reason = "Municipality safety inspection cleared", expectedRowVersion = 2 });
        Assert.Equal(HttpStatusCode.OK, resumeRes.StatusCode);
        using (var resumeDoc = JsonDocument.Parse(await resumeRes.Content.ReadAsStringAsync()))
        {
            Assert.Equal("Active", resumeDoc.RootElement.GetProperty("lifecycleStatus").GetString());
        }

        using var resumedWrite = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/contractor/projects/prj_s5_active/milestones",
            pmToken,
            new { title = "Foundation Footings", weightPercentage = 10 });
        Assert.Equal(HttpStatusCode.Created, resumedWrite.StatusCode);

        // Completed project cannot be placed on hold
        using var completedHold = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/admin/projects/prj_s5_done/hold",
            adminToken,
            new { reason = "Should fail for completed projects", expectedRowVersion = 1 });
        Assert.Equal(HttpStatusCode.Conflict, completedHold.StatusCode);

        // 3. Org suspend persists AccountStatus, revokes active PM sessions, and blocks execution writes
        using var suspendOrgRes = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/admin/organisations/org_s5_build/suspend",
            adminToken,
            new { reason = "CIDA license expired", expectedRowVersion = 1 });
        Assert.Equal(HttpStatusCode.OK, suspendOrgRes.StatusCode);
        using (var suspendDoc = JsonDocument.Parse(await suspendOrgRes.Content.ReadAsStringAsync()))
        {
            Assert.Equal("Suspended", suspendDoc.RootElement.GetProperty("accountStatus").GetString());
        }

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var org = await db.Organisations.AsNoTracking().FirstAsync(o => o.Id == "org_s5_build");
            Assert.Equal("Suspended", org.AccountStatus);

            var activePmSessions = await db.Set<AuthSession>().AsNoTracking()
                .CountAsync(s => s.UserId == "usr_s5_pm" && s.RevokedAt == null);
            Assert.Equal(0, activePmSessions);
        }

        using var blockedAfterOrgSuspend = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/contractor/projects/prj_s5_active/milestones",
            pmToken,
            new { title = "Should fail while org suspended", weightPercentage = 10 });
        Assert.True(
            blockedAfterOrgSuspend.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.Conflict,
            $"Expected 401/403/409 when org suspended, got {(int)blockedAfterOrgSuspend.StatusCode}");
    }

    [Fact]
    public async Task User_restriction_policy_ref_admin_name_and_audit_log_masking_filter_correctly()
    {
        var dbName = "step5_audit_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName);
        await SeedGovernanceScenarioAsync(factory.Services);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            db.Set<AuditLogEvent>().AddRange(
                new AuditLogEvent
                {
                    Id = "aud_s5_signin",
                    EntityType = "AuthSession",
                    EntityId = "usr_s5_pm",
                    ActionType = "SignInSuccess",
                    ActorUserId = "usr_s5_pm",
                    ActorRole = "ContractorPm",
                    Summary = "Contractor login ok",
                    IpAddress = "203.0.113.42",
                    OccurredAt = Now.AddMinutes(-2)
                },
                new AuditLogEvent
                {
                    Id = "aud_s5_milestone",
                    EntityType = "Milestone",
                    EntityId = "ms_s5_1",
                    ActionType = "MilestoneUpdated",
                    ActorUserId = "usr_s5_pm",
                    ActorRole = "ContractorPm",
                    Summary = "TargetNeedleActivity executed on site",
                    IpAddress = "198.51.100.77",
                    OccurredAt = Now.AddMinutes(-1)
                });
            await db.SaveChangesAsync();
        }

        var adminToken = await IssueSessionAsync(factory.Services, "usr_s5_admin", AccountCategories.PlatformAdmin, mfaVerified: true);
        using var client = factory.CreateClient();

        // Restrict user with custom policyRef -> GET detail returns real policyRef and real actingAdminName
        using var restrictRes = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/admin/users/usr_s5_pm/restrict",
            adminToken,
            new { action = "Suspend", policyRef = "POL-SEC-09", reason = "Repeated unverified claim attempts", expectedRowVersion = 1 });
        Assert.Equal(HttpStatusCode.OK, restrictRes.StatusCode);

        using (var restrictDoc = JsonDocument.Parse(await restrictRes.Content.ReadAsStringAsync()))
        {
            var history = restrictDoc.RootElement.GetProperty("restrictionHistory");
            Assert.True(history.GetArrayLength() >= 1);
            var latest = history[0];
            Assert.Equal("POL-SEC-09", latest.GetProperty("policyRef").GetString());
            Assert.Equal("Repeated unverified claim attempts", latest.GetProperty("reason").GetString());
            Assert.Equal("Amani Perera Admin", latest.GetProperty("actingAdminName").GetString());
        }

        // Activity audit log tab excludes SignInSuccess, masks IP, and resolves actorName
        using var activityRes = await SendAsync(
            client,
            HttpMethod.Get,
            "/v1/admin/audit-logs?category=activity&search=TargetNeedleActivity",
            adminToken);
        Assert.Equal(HttpStatusCode.OK, activityRes.StatusCode);
        using (var actDoc = JsonDocument.Parse(await activityRes.Content.ReadAsStringAsync()))
        {
            var items = actDoc.RootElement.GetProperty("items");
            Assert.Equal(1, items.GetArrayLength());
            var item = items[0];
            Assert.Equal("Nimal Contractor PM", item.GetProperty("actorName").GetString());
            Assert.Equal("198.51.100.*", item.GetProperty("sourceIpMasked").GetString());
        }

        using var activitySignInRes = await SendAsync(
            client,
            HttpMethod.Get,
            "/v1/admin/audit-logs?category=activity&search=SignInSuccess",
            adminToken);
        Assert.Equal(HttpStatusCode.OK, activitySignInRes.StatusCode);
        using (var signInDoc = JsonDocument.Parse(await activitySignInRes.Content.ReadAsStringAsync()))
        {
            Assert.Equal(0, signInDoc.RootElement.GetProperty("items").GetArrayLength());
        }
    }

    private static async Task SeedGovernanceScenarioAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();

        db.Organisations.Add(new Organisation
        {
            Id = "org_s5_build",
            OwnerPmUserId = "usr_s5_pm",
            LegalName = "Serendib Build Co (Pvt) Ltd",
            TradingName = "Serendib Build Co",
            BusinessRegNo = "PV-5501",
            LocationSummary = "Colombo",
            HeadOfficeAddress = "No 10 Nawala Rd, Colombo",
            ServiceCategories = ["Residential"],
            ServiceDistricts = ["Colombo"],
            CidaGrade = "C2",
            VerificationState = "Verified",
            AccountStatus = "Active",
            CreatedAt = Now.AddDays(-30)
        });

        db.Users.AddRange(
            new User
            {
                Id = "usr_s5_admin",
                Email = "admin-s5@buildzync.test",
                Phone = "+94775000001",
                PasswordHash = "x",
                FullName = "Amani Perera Admin",
                AccountCategory = AccountCategories.PlatformAdmin,
                AccountState = AccountStates.Active,
                MfaEnabled = true,
                TokenVersion = 1,
                RegisteredAt = Now.AddDays(-60)
            },
            new User
            {
                Id = "usr_s5_owner",
                Email = "owner-s5@buildzync.test",
                Phone = "+94775000002",
                PasswordHash = "x",
                FullName = "Kasun Owner",
                AccountCategory = AccountCategories.ProjectOwner,
                AccountState = AccountStates.Active,
                TokenVersion = 1,
                RegisteredAt = Now.AddDays(-40)
            },
            new User
            {
                Id = "usr_s5_pm",
                Email = "pm-s5@buildzync.test",
                Phone = "+94775000003",
                PasswordHash = "x",
                FullName = "Nimal Contractor PM",
                AccountCategory = AccountCategories.ContractorPm,
                AccountState = AccountStates.Active,
                OrganisationId = "org_s5_build",
                TokenVersion = 1,
                RegisteredAt = Now.AddDays(-40)
            });

        db.Projects.AddRange(
            new Project
            {
                Id = "prj_s5_active",
                ProjectCode = "BZ-2026-S5A",
                Title = "Nawala Governance Villa",
                Location = "Colombo",
                District = "Colombo",
                ProjectType = "Residential New Build",
                OriginType = "OwnerTender",
                Status = "ACTIVE",
                OwnerUserId = "usr_s5_owner",
                AwardedContractorOrgId = "org_s5_build",
                ApprovedContractMinorUnits = 50_000_000L,
                RowVersion = 1,
                CreatedAt = Now.AddDays(-10),
                UpdatedAt = Now.AddDays(-5)
            },
            new Project
            {
                Id = "prj_s5_done",
                ProjectCode = "BZ-2026-S5D",
                Title = "Kandy Completed Annex",
                Location = "Kandy",
                District = "Kandy",
                ProjectType = "Residential Extension",
                OriginType = "OwnerTender",
                Status = "COMPLETED",
                OwnerUserId = "usr_s5_owner",
                AwardedContractorOrgId = "org_s5_build",
                ApprovedContractMinorUnits = 20_000_000L,
                RowVersion = 1,
                CreatedAt = Now.AddDays(-90),
                UpdatedAt = Now.AddDays(-2)
            });

        db.Set<OwnerDecisionItem>().Add(new OwnerDecisionItem
        {
            Id = "dec_s5",
            ProjectId = "prj_s5_active",
            DecisionCode = "DEC-S5-01",
            Title = "Lobby Floor Tiles",
            Description = "Select tiles",
            Category = "Finishes",
            Status = "Pending",
            DueDate = new DateOnly(2027, 3, 1),
            CreatedAt = Now
        });
        db.Set<DecisionOption>().Add(new DecisionOption
        {
            Id = "opt_s5",
            DecisionItemId = "dec_s5",
            OptionName = "Lanka Porcelain",
            Brand = "Lanka Tiles",
            ImageUrl = "https://cdn.buildzync.test/tile-s5.jpg",
            UnitCostImpactMinorUnits = 0L,
            CreatedAt = Now
        });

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
            ClientLabel = "Step5Test"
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
            builder.UseSetting("BuildZync:Session:Issuer", "https://step5.buildzync.test");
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

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string url, string token)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(req);
    }

    private static Task<HttpResponseMessage> SendJsonAsync(HttpClient client, HttpMethod method, string url, string token, object body)
    {
        var req = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(req);
    }
}
