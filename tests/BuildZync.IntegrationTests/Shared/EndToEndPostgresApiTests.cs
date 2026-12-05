using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using BuildZync.Api.Authentication;
using BuildZync.Api.Endpoints.Tender;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.ActiveProject;
using BuildZync.Contracts.Modules.AdminGovernance;
using BuildZync.Contracts.Modules.Communications;
using BuildZync.Contracts.Modules.DecisionsVariations;
using BuildZync.Contracts.Modules.Documents;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Contracts.Modules.Tender.Proposed;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Full end-to-end integration test against live PostgreSQL with real M1 JWT Bearer authentication
/// and zero synthetic fixtures. Skipped unless <c>BUILDZYNC_E2E_POSTGRES_CONNECTION</c> is set.
/// </summary>
[Collection("LivePostgresE2e")]
public sealed class EndToEndPostgresApiTests
{
    public const string ConnectionVariable = "BUILDZYNC_E2E_POSTGRES_CONNECTION";
    public const string ApprovalVariable = "BUILDZYNC_E2E_APPROVED_DATABASE";
    public const string LocalE2eDatabaseName = "buildzync_m811_live_e2e_20261129";
    public const string LiveR2DatabaseName = "buildzync_m811_live_r2_20261129";

    internal static PostgresTargetRule GetTargetRule(bool liveR2Mode = false) =>
        new(
            liveR2Mode ? "M8-11 Live R2 E2E" : "M8-11 Local PG E2E",
            [liveR2Mode ? LiveR2DatabaseName : LocalE2eDatabaseName],
            RequireApprovalMatch: true);

    internal static string RequireApprovedE2eConnection(bool liveR2Mode = false, Func<string, string?>? readEnv = null)
    {
        var getVar = readEnv ?? Environment.GetEnvironmentVariable;
        var builder = PostgresTestTargetGuard.RequireApprovedTarget(
            GetTargetRule(liveR2Mode),
            getVar(ConnectionVariable),
            getVar(ApprovalVariable),
            getVar);
        return builder.ConnectionString;
    }

    private const string Issuer = "https://e2e.buildzync.test/auth";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    [LocalPostgresE2eFact]
    public async Task Full_End_To_End_Http_To_Postgres_Flow_Works_Across_All_Modules()
    {
        var connection = RequireApprovedE2eConnection();

        using var rsa = RSA.Create(3072);
        var keyPem = rsa.ExportPkcs8PrivateKeyPem();

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", connection);
            builder.UseSetting(SyntheticFixtureEnvironment.EnableConfigKey, "false");
            builder.ConfigureServices(services =>
            {
                var devKeys = new DevelopmentUserSecretsSigningKeyProvider(keyPem);
                var devGate = new DevelopmentConfiguredSessionIssuanceGate(true);
                services.RemoveAll<IBuildZyncSigningKeyProvider>();
                services.RemoveAll<ISessionIssuanceGate>();
                services.RemoveAll<BuildZyncAccessTokenIssuer>();
                services.AddSingleton<IBuildZyncSigningKeyProvider>(devKeys);
                services.AddSingleton<ISessionIssuanceGate>(devGate);
                services.AddSingleton(new BuildZyncAccessTokenIssuer(Issuer, devKeys, devGate));
                services.AddBuildZyncJwtBearerAuthentication(Issuer, devKeys);
            });
        });

        var suffix = Guid.NewGuid().ToString("N")[..10];
        var ownerGuid = Guid.NewGuid();
        var pmGuid = Guid.NewGuid();
        var supGuid = Guid.NewGuid();
        var adminGuid = Guid.NewGuid();
        var orgGuid = Guid.NewGuid();
        var projectGuid = Guid.NewGuid();
        var wpGuid = Guid.NewGuid();
        var msGuid = Guid.NewGuid();
        var taskGuid = Guid.NewGuid();

        var ownerId = $"usr_{ownerGuid:N}";
        var pmId = $"usr_{pmGuid:N}";
        var supId = $"usr_{supGuid:N}";
        var adminId = $"usr_{adminGuid:N}";
        var orgId = $"org_{orgGuid:N}";
        var projectId = $"prj_{projectGuid:N}";
        var wpId = wpGuid.ToString("D");
        var msId = msGuid.ToString("D");
        var taskId = taskGuid.ToString("D");

        var ownerFam = $"fam_own_{suffix}";
        var pmFam = $"fam_pm_{suffix}";
        var supFam = $"fam_sup_{suffix}";
        var admFam = $"fam_adm_{suffix}";

        string? draftProjectId = null;
        var now = DateTimeOffset.UtcNow;

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            await db.Database.MigrateAsync();

            var pmUser = new User
            {
                Id = pmId,
                FullName = "E2E Contractor PM",
                Email = $"e2e-pm-{suffix}@buildzync.test",
                Phone = "+94770000002",
                AccountCategory = AccountCategories.ContractorPm,
                AccountState = AccountStates.Active,
                OrganisationId = null,
                RegisteredAt = now
            };
            var supUser = new User
            {
                Id = supId,
                FullName = "E2E Supervisor",
                Email = $"e2e-sup-{suffix}@buildzync.test",
                Phone = "+94770000003",
                AccountCategory = AccountCategories.SiteSupervisor,
                AccountState = AccountStates.Active,
                OrganisationId = null,
                RegisteredAt = now
            };

            db.Users.AddRange(
                new User
                {
                    Id = ownerId,
                    FullName = "E2E Owner",
                    Email = $"e2e-owner-{suffix}@buildzync.test",
                    Phone = "+94770000001",
                    AccountCategory = AccountCategories.ProjectOwner,
                    AccountState = AccountStates.Active,
                    RegisteredAt = now
                },
                pmUser,
                supUser,
                new User
                {
                    Id = adminId,
                    FullName = "E2E Admin",
                    Email = $"e2e-admin-{suffix}@buildzync.test",
                    Phone = "+94770000004",
                    AccountCategory = AccountCategories.PlatformAdmin,
                    AccountState = AccountStates.Active,
                    MfaEnabled = true,
                    RegisteredAt = now
                });
            await db.SaveChangesAsync();

            db.Organisations.Add(new Organisation
            {
                Id = orgId,
                OwnerPmUserId = pmId,
                LegalName = $"E2E Builders {suffix} Pvt Ltd",
                TradingName = $"E2E Builders {suffix}",
                BusinessRegNo = $"BRN-E2E-{suffix}",
                CidaGrade = "C4",
                LocationSummary = "Colombo",
                HeadOfficeAddress = "Colombo 03",
                ServiceCategories = ["Residential"],
                ServiceDistricts = ["Colombo"],
                ExperienceYears = 8,
                VerificationState = "Verified",
                CreatedAt = now
            });
            await db.SaveChangesAsync();

            pmUser.OrganisationId = orgId;
            supUser.OrganisationId = orgId;
            await db.SaveChangesAsync();

            db.Set<OrganisationMembership>().Add(new OrganisationMembership
            {
                Id = $"om_{suffix}",
                OrgId = orgId,
                UserId = pmId,
                MembershipRole = AccountCategories.ContractorPm,
                Status = "Active",
                JoinedAt = now,
                CreatedAt = now
            });

            db.Projects.Add(new Project
            {
                Id = projectId,
                OwnerUserId = ownerId,
                AwardedContractorOrgId = orgId,
                Title = $"E2E Villa {suffix}",
                ProjectCode = $"E2E-{suffix[..6].ToUpperInvariant()}",
                ProjectType = "Residential",
                Location = "Colombo 07",
                District = "Colombo",
                ApprovedContractMinorUnits = 25000000L,
                Status = "Active",
                CurrentPhase = "Execution",
                CreatedAt = now,
                UpdatedAt = now
            });

            db.Set<ProjectMembership>().AddRange(
                new ProjectMembership
                {
                    Id = $"pm_own_{suffix}",
                    ProjectId = projectId,
                    UserId = ownerId,
                    Role = AccountCategories.ProjectOwner,
                    Status = "Active",
                    CreatedAt = now
                },
                new ProjectMembership
                {
                    Id = $"pm_pm_{suffix}",
                    ProjectId = projectId,
                    UserId = pmId,
                    OrgId = orgId,
                    Role = AccountCategories.ContractorPm,
                    Status = "Active",
                    CreatedAt = now
                },
                new ProjectMembership
                {
                    Id = $"pm_sup_{suffix}",
                    ProjectId = projectId,
                    UserId = supId,
                    OrgId = orgId,
                    Role = AccountCategories.SiteSupervisor,
                    Status = "Active",
                    CreatedAt = now
                });

            db.Set<StaffAssignment>().Add(new StaffAssignment
            {
                Id = $"sa_{suffix}",
                OrgId = orgId,
                UserId = supId,
                ProjectId = projectId,
                AssignedRole = AccountCategories.SiteSupervisor,
                AssignedByUserId = pmId,
                IsActive = true,
                AssignedAt = now
            });

            db.Set<WorkPackage>().Add(new WorkPackage
            {
                Id = wpId,
                ProjectId = projectId,
                Code = "WP-01",
                Title = "Substructure",
                DisplayOrder = 1,
                CreatedAt = now
            });

            db.Set<Milestone>().Add(new Milestone
            {
                Id = msId,
                ProjectId = projectId,
                WorkPackageId = wpId,
                Title = "Foundation",
                SequenceOrder = 1,
                WeightPercentage = 100m,
                TargetDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(30)),
                Status = "InProgress",
                PlannedAmountMinorUnits = 10000000L,
                TotalClaimableAmountMinorUnits = 10000000L,
                CreatedAt = now
            });

            db.Set<ProjectTask>().Add(new ProjectTask
            {
                Id = taskId,
                ProjectId = projectId,
                MilestoneId = msId,
                WorkPackageId = wpId,
                TaskCode = "TSK-01",
                Title = "Excavation",
                Status = "NotStarted",
                PlannedStartDate = DateOnly.FromDateTime(now.UtcDateTime),
                PlannedEndDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(7)),
                CreatedAt = now,
                UpdatedAt = now,
                RowVersion = 1L
            });

            db.Set<AuthSession>().AddRange(
                CreateSession($"ses_own_{suffix}", ownerId, ownerFam, now, mfa: false),
                CreateSession($"ses_pm_{suffix}", pmId, pmFam, now, mfa: false),
                CreateSession($"ses_sup_{suffix}", supId, supFam, now, mfa: false),
                CreateSession($"ses_adm_{suffix}", adminId, admFam, now, mfa: true));

            await db.SaveChangesAsync();
        }

        try
        {
            var tokenIssuer = factory.Services.GetRequiredService<BuildZyncAccessTokenIssuer>();
            var ownerJwt = tokenIssuer.Issue(new TrustedSessionIdentity(ownerId, AccountCategories.ProjectOwner, AccountStates.Active, ownerFam, false), now).Value;
            var pmJwt = tokenIssuer.Issue(new TrustedSessionIdentity(pmId, AccountCategories.ContractorPm, AccountStates.Active, pmFam, false), now).Value;
            var supJwt = tokenIssuer.Issue(new TrustedSessionIdentity(supId, AccountCategories.SiteSupervisor, AccountStates.Active, supFam, false), now).Value;
            var adminJwt = tokenIssuer.Issue(new TrustedSessionIdentity(adminId, AccountCategories.PlatformAdmin, AccountStates.Active, admFam, true), now).Value;

            using var ownerClient = AuthClient(factory, ownerJwt);
            using var pmClient = AuthClient(factory, pmJwt);
            using var supClient = AuthClient(factory, supJwt);
            using var adminClient = AuthClient(factory, adminJwt);

            // 1. Health + Identity
            var healthDb = await ownerClient.GetAsync("/health/db");
            Assert.Equal(HttpStatusCode.OK, healthDb.StatusCode);

            var meResp = await ownerClient.GetAsync("/v1/me");
            Assert.Equal(HttpStatusCode.OK, meResp.StatusCode);

            // 2. M2 Owner Project Draft CRUD + Public Contractor Directory + Invitations + Quotations
            var createDraftResp = await ownerClient.PostAsJsonAsync("/v1/owner/projects", new OwnerProjectWriteRequest
            {
                Title = $"Draft House {suffix}",
                District = "Colombo",
                Location = "Nugegoda",
                ProjectType = "Residential"
            });
            var createDraftBody = await createDraftResp.Content.ReadAsStringAsync();
            Assert.True(createDraftResp.StatusCode == HttpStatusCode.Created, createDraftBody);
            using (var doc = JsonDocument.Parse(createDraftBody))
            {
                draftProjectId = doc.RootElement.GetProperty("projectId").GetString();
            }
            Assert.False(string.IsNullOrWhiteSpace(draftProjectId));

            var readDraftResp = await ownerClient.GetAsync($"/v1/owner/projects/{draftProjectId}");
            Assert.Equal(HttpStatusCode.OK, readDraftResp.StatusCode);

            var dirResp = await ownerClient.GetAsync("/v1/public/contractors");
            Assert.Equal(HttpStatusCode.OK, dirResp.StatusCode);
            Assert.Contains(orgId, await dirResp.Content.ReadAsStringAsync(), StringComparison.Ordinal);

            var issueInvResp = await ownerClient.PostAsJsonAsync(
                $"/v1/owner/projects/{draftProjectId}/invitations",
                new IssueTenderInvitationsRequest(
                    Kind: "DirectQuotation",
                    ContractorOrgIds: [orgId],
                    SubmissionDeadline: DateOnly.FromDateTime(now.UtcDateTime.AddDays(14))));
            var issueInvBody = await issueInvResp.Content.ReadAsStringAsync();
            Assert.True(issueInvResp.StatusCode == HttpStatusCode.Created, issueInvBody);

            var listTendersResp = await pmClient.GetAsync("/v1/contractor/tenders");
            Assert.Equal(HttpStatusCode.OK, listTendersResp.StatusCode);
            Assert.Contains(draftProjectId!, await listTendersResp.Content.ReadAsStringAsync(), StringComparison.Ordinal);

            // 3. ActiveProject Read + Planning Summary + Task Execution CRUD -> PostgreSQL
            var snapResp = await ownerClient.GetAsync($"/v1/active/projects/{projectGuid}");
            var snapBody = await snapResp.Content.ReadAsStringAsync();
            Assert.True(snapResp.StatusCode == HttpStatusCode.OK, snapBody);
            var snap = JsonSerializer.Deserialize<ActiveProjectSnapshotDto>(snapBody, JsonOptions)!;
            Assert.Equal($"E2E Villa {suffix}", snap.Title);
            Assert.NotNull(snap.ContractValue);

            var supSnapResp = await supClient.GetAsync($"/v1/active/projects/{projectGuid}");
            var supSnap = JsonSerializer.Deserialize<ActiveProjectSnapshotDto>(await supSnapResp.Content.ReadAsStringAsync(), JsonOptions)!;
            Assert.Null(supSnap.ContractValue);

            var planningSummaryResp = await ownerClient.GetAsync($"/v1/active/projects/{projectGuid}/planning");
            Assert.Equal(HttpStatusCode.OK, planningSummaryResp.StatusCode);

            var assignResp = await pmClient.PostAsJsonAsync(
                $"/v1/contractor/projects/{projectGuid}/tasks/{taskGuid}/assign",
                new TaskAssignRequest(supGuid, ExpectedRowVersion: 1));
            Assert.True(assignResp.StatusCode == HttpStatusCode.OK, await assignResp.Content.ReadAsStringAsync());

            var startResp = await supClient.PostAsJsonAsync(
                $"/v1/supervisor/projects/{projectGuid}/tasks/{taskGuid}/start",
                new TaskStartRequest(ExpectedRowVersion: 2));
            Assert.True(startResp.StatusCode == HttpStatusCode.OK, await startResp.Content.ReadAsStringAsync());

            var progressResp = await supClient.PostAsJsonAsync(
                $"/v1/supervisor/projects/{projectGuid}/tasks/{taskGuid}/progress",
                new TaskProgressRequest(CompletionPct: 45, ExpectedRowVersion: 3));
            Assert.True(progressResp.StatusCode == HttpStatusCode.OK, await progressResp.Content.ReadAsStringAsync());

            // 4. Daily Report -> PostgreSQL
            var drResp = await supClient.PostAsJsonAsync(
                $"/v1/supervisor/projects/{projectGuid}/daily-reports/drafts",
                new DailyReportDraftRequest(DateOnly.FromDateTime(now.UtcDateTime), "SunnyClear"));
            var drBody = await drResp.Content.ReadAsStringAsync();
            Assert.True(drResp.IsSuccessStatusCode, drBody);
            var reportIdStr = JsonDocument.Parse(drBody).RootElement.GetProperty("reportId").GetString()!;
            var listDrResp = await pmClient.GetAsync($"/v1/projects/{projectGuid}/daily-reports");
            Assert.Equal(HttpStatusCode.OK, listDrResp.StatusCode);
            Assert.Contains(reportIdStr, await listDrResp.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

            // 5. Variation -> PostgreSQL
            var varResp = await pmClient.PostAsJsonAsync(
                $"/v1/contractor/projects/{projectGuid}/variations",
                new VariationCreateRequest($"VO-{suffix[..4]}", "Extra Beam", "Reinforce slab", 250000L, 3));
            Assert.True(varResp.IsSuccessStatusCode, $"Variation POST failed {(int)varResp.StatusCode}: {await varResp.Content.ReadAsStringAsync()}");
            var listVarResp = await pmClient.GetAsync($"/v1/projects/{projectGuid}/variations");
            Assert.Contains("Extra Beam", await listVarResp.Content.ReadAsStringAsync(), StringComparison.Ordinal);

            // 6. Document -> PostgreSQL
            var docResp = await pmClient.PostAsJsonAsync(
                $"/v1/contractor/projects/{projectGuid}/documents",
                new DocumentRegisterRequest("Structural Plan", $"DOC-{suffix[..4]}", "ArchitecturalDrawing", "Rev-01", $"org/{orgId}/doc-{suffix}.pdf", "application/pdf", 1024L, true));
            Assert.True(docResp.IsSuccessStatusCode, await docResp.Content.ReadAsStringAsync());
            var listDocResp = await pmClient.GetAsync($"/v1/projects/{projectGuid}/documents");
            Assert.Contains("Structural Plan", await listDocResp.Content.ReadAsStringAsync(), StringComparison.Ordinal);

            // 7. Chat Thread + Message -> PostgreSQL
            var threadResp = await pmClient.PostAsJsonAsync(
                $"/v1/projects/{projectGuid}/chat/threads",
                new ChatOpenThreadRequest("OwnerContractor"));
            var threadBody = await threadResp.Content.ReadAsStringAsync();
            Assert.True(threadResp.IsSuccessStatusCode, threadBody);
            var threadJson = JsonDocument.Parse(threadBody).RootElement;
            var threadId = threadJson.TryGetProperty("threadId", out var tidProp)
                ? tidProp.GetGuid()
                : threadJson.GetProperty("id").GetGuid();

            var msgResp = await pmClient.PostAsJsonAsync(
                $"/v1/projects/{projectGuid}/chat/threads/{threadId}/messages",
                new ChatPostMessageRequest("Site mobilization complete"));
            Assert.True(msgResp.IsSuccessStatusCode, await msgResp.Content.ReadAsStringAsync());
            var listMsgs = await pmClient.GetAsync($"/v1/projects/{projectGuid}/chat/threads/{threadId}/messages");
            Assert.Contains("Site mobilization complete", await listMsgs.Content.ReadAsStringAsync(), StringComparison.Ordinal);

            // 8. AdminGovernance with real MFA JWT -> PostgreSQL
            var dashResp = await adminClient.GetAsync("/v1/admin/dashboard");
            Assert.True(dashResp.StatusCode == HttpStatusCode.OK, await dashResp.Content.ReadAsStringAsync());

            var annResp = await adminClient.PostAsJsonAsync(
                "/v1/admin/announcements",
                new AdminAnnouncementCreateRequest($"Notice {suffix}", "Scheduled maintenance"));
            Assert.True(annResp.IsSuccessStatusCode, await annResp.Content.ReadAsStringAsync());

            var setResp = await adminClient.PostAsJsonAsync(
                "/v1/admin/settings",
                new AdminSettingUpsertRequest($"e2e.flag.{suffix}", "OperationalToggle", "enabled"));
            Assert.True(setResp.IsSuccessStatusCode, await setResp.Content.ReadAsStringAsync());

            // 9. Owner Advisory endpoint
            var advResp = await ownerClient.PostAsJsonAsync("/v1/owner/advisory/scope-draft", new
            {
                projectId = draftProjectId,
                projectType = "Residential",
                district = "Colombo",
                location = "Nugegoda",
                ownerDescription = "Two-storey residential home"
            });
            Assert.True(advResp.StatusCode == HttpStatusCode.OK, await advResp.Content.ReadAsStringAsync());
        }
        finally
        {
            using var cleanupScope = factory.Services.CreateScope();
            var db = cleanupScope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var projectIds = draftProjectId is null ? new[] { projectId } : new[] { projectId, draftProjectId };

            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM notification_delivery_attempts WHERE notification_id IN (SELECT id FROM notifications WHERE project_id = {projectId})");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM notifications WHERE project_id = {projectId}");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM project_chat_messages WHERE project_id = {projectId}");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM project_chat_threads WHERE project_id = {projectId}");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM document_revisions WHERE project_id = {projectId}");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM project_documents WHERE project_id = {projectId}");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM file_assets WHERE project_id = {projectId}");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM variation_line_items WHERE variation_id IN (SELECT id FROM variation_requests WHERE project_id = {projectId})");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM variation_requests WHERE project_id = {projectId}");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM daily_site_reports WHERE project_id = {projectId}");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM project_tasks WHERE project_id = {projectId}");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM milestones WHERE project_id = {projectId}");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM work_packages WHERE project_id = {projectId}");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM staff_assignments WHERE project_id = {projectId}");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM project_memberships WHERE project_id = {projectId}");
            if (draftProjectId is not null)
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM tender_invitations WHERE project_id = {draftProjectId}");
                await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM tender_rounds WHERE project_id = {draftProjectId}");
                await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM projects WHERE id = {draftProjectId}");
            }
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM projects WHERE id = {projectId}");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM platform_announcements WHERE created_by_admin_id = {adminId}");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM policy_help_docs WHERE last_updated_by_admin_id = {adminId}");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM audit_log_events WHERE actor_user_id = {adminId}");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM organisation_memberships WHERE org_id = {orgId}");
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE users SET organisation_id = NULL WHERE id IN ({ownerId}, {pmId}, {supId}, {adminId})");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM auth_sessions WHERE user_id IN ({ownerId}, {pmId}, {supId}, {adminId})");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM organisations WHERE id = {orgId}");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM users WHERE id IN ({ownerId}, {pmId}, {supId}, {adminId})");
            _ = projectIds;
        }
    }

    private static AuthSession CreateSession(string id, string userId, string familyId, DateTimeOffset now, bool mfa) => new()
    {
        Id = id,
        UserId = userId,
        FamilyId = familyId,
        RefreshTokenHash = $"hash_{id}",
        CreatedAt = now,
        ExpiresAt = now.AddHours(1),
        FamilyExpiresAt = now.AddDays(1),
        UserTokenVersion = 1,
        MfaVerifiedAt = mfa ? now : null,
        LastUsedAt = now
    };

    private static HttpClient AuthClient(WebApplicationFactory<Program> factory, string jwt)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        return client;
    }
}

/// <summary>
/// Visible skip unless an explicit disposable Postgres connection is authorized for local E2E.
/// </summary>
public sealed class LocalPostgresE2eFactAttribute : FactAttribute
{
    public LocalPostgresE2eFactAttribute()
    {
        if (!PostgresTestTargetGuard.IsAuthorizedTargetConfigured(
                EndToEndPostgresApiTests.GetTargetRule(liveR2Mode: false),
                EndToEndPostgresApiTests.ConnectionVariable,
                EndToEndPostgresApiTests.ApprovalVariable))
        {
            Skip =
                $"NOT_RUN. Set {EndToEndPostgresApiTests.ConnectionVariable} and {EndToEndPostgresApiTests.ApprovalVariable}={EndToEndPostgresApiTests.LocalE2eDatabaseName} for the authorized local Postgres E2E database.";
        }
    }
}
