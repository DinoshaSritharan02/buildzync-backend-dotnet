using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api;
using BuildZync.Application.Identity.Onboarding;
using BuildZync.Domain.Modules.Administration;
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

public sealed class Step2SupervisorAuthIsolationTests
{
    private const string ModelOnlyConnection =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public async Task Supervisor_cannot_read_write_or_access_files_on_unassigned_org_project()
    {
        var dbName = "step2_iso_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName, new CapturingOtpSink());
        using var client = factory.CreateClient();

        await SeedTwoProjectOrgAsync(factory.Services);
        var supToken = await IssueSessionAsync(factory.Services, "usr_s2_sup1", AccountCategories.SiteSupervisor, "org_s2");

        // Project A is assigned -> 200 OK
        var okOps = await SendAsync(client, HttpMethod.Get, "/v1/supervisor/projects/prj_s2_a/operations", supToken);
        Assert.Equal(HttpStatusCode.OK, okOps.StatusCode);

        // Project B is in same org, NOT assigned -> 403 Forbidden across read/write/files
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(client, HttpMethod.Get, "/v1/supervisor/projects/prj_s2_b/operations", supToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendJsonAsync(client, HttpMethod.Post, "/v1/supervisor/projects/prj_s2_b/workers", supToken, new { fullName = "X", trade = "Mason" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendJsonAsync(client, HttpMethod.Post, "/v1/supervisor/projects/prj_s2_b/daily-reports", supToken, new { reportDate = "2026-12-02", weatherCondition = "Clear", summaryOfWork = "Unauthorized", labourHeadcount = 5 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendJsonAsync(client, HttpMethod.Post, "/v1/supervisor/projects/prj_s2_b/attendance", supToken, new { workerId = "wf_b", date = "2026-12-02", status = "Present" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendJsonAsync(client, HttpMethod.Post, "/v1/files/presign-upload", supToken, new { projectId = "prj_s2_b", purpose = "SitePhoto", fileName = "site.jpg", mimeType = "image/jpeg", sizeBytes = 1024 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(client, HttpMethod.Get, "/v1/files/fa_s2_b/download-url", supToken)).StatusCode);
    }

    [Fact]
    public async Task Revoking_one_assignment_blocks_only_that_project_and_preserves_other_project_access()
    {
        var dbName = "step2_revoke_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName, new CapturingOtpSink());
        using var client = factory.CreateClient();

        await SeedTwoProjectOrgAsync(factory.Services);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            db.Set<StaffAssignment>().Add(new StaffAssignment
            {
                Id = "sa_s2_b", OrgId = "org_s2", UserId = "usr_s2_sup1", ProjectId = "prj_s2_b",
                AssignedRole = AccountCategories.SiteSupervisor, AssignedByUserId = "usr_s2_pm",
                IsActive = true, AssignedAt = Now
            });
            db.Set<ProjectMembership>().Add(new ProjectMembership
            {
                Id = "pm_s2_b", ProjectId = "prj_s2_b", UserId = "usr_s2_sup1", OrgId = "org_s2",
                Role = AccountCategories.SiteSupervisor, Status = "Active", CreatedAt = Now
            });
            await db.SaveChangesAsync();
        }

        var pmToken = await IssueSessionAsync(factory.Services, "usr_s2_pm", AccountCategories.ContractorPm, "org_s2");
        var supToken = await IssueSessionAsync(factory.Services, "usr_s2_sup1", AccountCategories.SiteSupervisor, "org_s2");

        // Revoke Project A assignment via per-assignment endpoint (not global account suspend)
        var revokeResp = await SendJsonAsync(client, HttpMethod.Post, "/v1/contractor/staff/assignments/sa_s2_a/revoke", pmToken, new { reason = "Shifted to Colombo B site only" });
        Assert.Equal(HttpStatusCode.OK, revokeResp.StatusCode);

        // Project A is now blocked on Ops + FileStorage; Project B remains accessible; user AccountState stays Active
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(client, HttpMethod.Get, "/v1/supervisor/projects/prj_s2_a/operations", supToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(client, HttpMethod.Get, "/v1/files/fa_s2_a/download-url", supToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, HttpMethod.Get, "/v1/supervisor/projects/prj_s2_b/operations", supToken)).StatusCode);

        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
        var supUser = await verifyDb.Users.AsNoTracking().SingleAsync(u => u.Id == "usr_s2_sup1");
        Assert.Equal(AccountStates.Active, supUser.AccountState);

        var memA = await verifyDb.Set<ProjectMembership>().AsNoTracking().SingleAsync(m => m.Id == "pm_s2_a");
        Assert.Equal("Revoked", memA.Status);

        var taskA = await verifyDb.Set<ProjectTask>().AsNoTracking().SingleAsync(t => t.Id == "tsk_s2_a");
        Assert.Null(taskA.AssignedToUserId);

        var assignedGuids = await DbIdCodec.GetAssignedProjectIdsAsync(
            verifyDb, "usr_s2_sup1", "org_s2", BuildZync.Domain.Common.ActorRole.SiteSupervisor, CancellationToken.None);
        Assert.Contains(DbIdCodec.ToGuid("prj_s2_b"), assignedGuids);
        Assert.DoesNotContain(DbIdCodec.ToGuid("prj_s2_a"), assignedGuids);
    }

    [Fact]
    public async Task Invite_dispatches_email_and_supervisor_po_detail_redacts_commercial_totals()
    {
        var dbName = "step2_po_invite_" + Guid.NewGuid().ToString("N");
        var capturingSink = new CapturingOtpSink();
        await using var factory = CreateFactory(dbName, capturingSink);
        using var client = factory.CreateClient();

        await SeedTwoProjectOrgAsync(factory.Services);
        var pmToken = await IssueSessionAsync(factory.Services, "usr_s2_pm", AccountCategories.ContractorPm, "org_s2");
        var supToken = await IssueSessionAsync(factory.Services, "usr_s2_sup1", AccountCategories.SiteSupervisor, "org_s2");

        // Invite sends email via IOtpNotificationSink
        var inviteResp = await SendJsonAsync(client, HttpMethod.Post, "/v1/contractor/staff/invitations", pmToken, new
        {
            fullName = "New Supervisor",
            email = "newsup@step2.lk",
            role = "SiteSupervisor",
            assignedProjectIds = new[] { "prj_s2_a" }
        });
        Assert.Equal(HttpStatusCode.OK, inviteResp.StatusCode);
        Assert.Single(capturingSink.SentInvites);
        Assert.Equal("newsup@step2.lk", capturingSink.SentInvites[0].Email);

        // Supervisor PO Detail endpoint redacts TotalAmountMinorUnits -> 0
        Guid projGuid;
        Guid poGuid;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            projGuid = Guid.NewGuid();
            poGuid = Guid.NewGuid();
            var dbProj = DbIdCodec.ToDbId(projGuid);
            db.Projects.Add(new Project
            {
                Id = dbProj, Title = "GUID Sup PO", ProjectCode = "PRJ-S2G", ProjectType = "House",
                Location = "Galle", District = "Galle", Status = "Active", OwnerUserId = "usr_s2_owner",
                AwardedContractorOrgId = "org_s2", CreatedAt = Now, UpdatedAt = Now
            });
            db.Set<StaffAssignment>().Add(new StaffAssignment
            {
                Id = "sa_s2_g", OrgId = "org_s2", UserId = "usr_s2_sup1", ProjectId = dbProj,
                AssignedRole = AccountCategories.SiteSupervisor, AssignedByUserId = "usr_s2_pm",
                IsActive = true, AssignedAt = Now
            });
            var vendor = new ExternalVendor { Id = "ven_s2", OrgId = "org_s2", VendorName = "Lanka Steel", ContactPerson = "Sales", Phone = "011", Address = "Colombo", Category = "Steel", CreatedAt = Now };
            var wp = new WorkPackage { Id = "wp_s2g", ProjectId = dbProj, Code = "WP-1", Title = "Sub", DisplayOrder = 1, CreatedAt = Now };
            var ms = new Milestone { Id = "ms_s2g", ProjectId = dbProj, WorkPackageId = wp.Id, Title = "MS1", SequenceOrder = 1, WeightPercentage = 100, TargetDate = new DateOnly(2027, 1, 1), Status = "InProgress", CreatedAt = Now };
            var tsk = new ProjectTask { Id = "tsk_s2g", ProjectId = dbProj, MilestoneId = ms.Id, WorkPackageId = wp.Id, TaskCode = "T1", Title = "Task", Status = "InProgress", PlannedStartDate = new DateOnly(2026, 12, 1), PlannedEndDate = new DateOnly(2026, 12, 30), CreatedAt = Now, UpdatedAt = Now };
            var mreq = new MaterialRequest { Id = "mreq_s2g", ProjectId = dbProj, TaskId = tsk.Id, RequestedByUserId = "usr_s2_pm", MaterialName = "Steel", Specification = "Grade 32", Unit = "kg", RequestedQty = 100, NeedByDate = new DateOnly(2026, 12, 10), Status = "Ordered", CreatedAt = Now };
            db.Set<ExternalVendor>().Add(vendor);
            db.Set<WorkPackage>().Add(wp);
            db.Set<Milestone>().Add(ms);
            db.Set<ProjectTask>().Add(tsk);
            db.Set<MaterialRequest>().Add(mreq);
            db.Set<ExternalPurchaseOrder>().Add(new ExternalPurchaseOrder
            {
                Id = DbIdCodec.ToDbId(poGuid), ProjectId = dbProj, OrgId = "org_s2", VendorId = vendor.Id,
                PoNumber = "PO-S2-001", MaterialRequestId = mreq.Id, Items = "[]", TotalAmountMinorUnits = 9_500_000L,
                Status = "IssuedExternal", IssuedByUserId = "usr_s2_pm", IssuedAt = Now, CreatedAt = Now
            });
            await db.SaveChangesAsync();
        }

        var poResp = await SendAsync(client, HttpMethod.Get, $"/v1/supervisor/projects/{projGuid:D}/purchase-orders/{poGuid:D}", supToken);
        Assert.Equal(HttpStatusCode.OK, poResp.StatusCode);
        var poJson = await poResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0L, poJson.GetProperty("totalAmountMinorUnits").GetInt64());
    }

    private static async Task SeedTwoProjectOrgAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
        db.Users.AddRange(
            new User { Id = "usr_s2_owner", FullName = "Owner", Email = "own_s2@test.lk", Phone = "+94770000001", PasswordHash = "x", AccountCategory = AccountCategories.ProjectOwner, AccountState = AccountStates.Active, RegisteredAt = Now, TokenVersion = 1 },
            new User { Id = "usr_s2_pm", FullName = "PM", Email = "pm_s2@test.lk", Phone = "+94770000002", PasswordHash = "x", AccountCategory = AccountCategories.ContractorPm, AccountState = AccountStates.Active, OrganisationId = "org_s2", RegisteredAt = Now, TokenVersion = 1 },
            new User { Id = "usr_s2_sup1", FullName = "Sup 1", Email = "sup1_s2@test.lk", Phone = "+94770000003", PasswordHash = "x", AccountCategory = AccountCategories.SiteSupervisor, AccountState = AccountStates.Active, OrganisationId = "org_s2", RegisteredAt = Now, TokenVersion = 1 });
        db.Organisations.Add(new Organisation
        {
            Id = "org_s2", OwnerPmUserId = "usr_s2_pm", LegalName = "S2 Builders", TradingName = "S2 Builders",
            BusinessRegNo = "BRN-S2", CidaGrade = "C1", LocationSummary = "Colombo", HeadOfficeAddress = "Colombo",
            ServiceCategories = ["Residential"], ServiceDistricts = ["Colombo"], VerificationState = "Verified",
            AccountStatus = "Active", CreatedAt = Now
        });
        db.Projects.AddRange(
            new Project { Id = "prj_s2_a", Title = "Site A", ProjectCode = "PRJ-S2A", ProjectType = "Villa", Location = "A", District = "Colombo", Status = "Active", OwnerUserId = "usr_s2_owner", AwardedContractorOrgId = "org_s2", CreatedAt = Now, UpdatedAt = Now },
            new Project { Id = "prj_s2_b", Title = "Site B", ProjectCode = "PRJ-S2B", ProjectType = "Villa", Location = "B", District = "Colombo", Status = "Active", OwnerUserId = "usr_s2_owner", AwardedContractorOrgId = "org_s2", CreatedAt = Now, UpdatedAt = Now });
        db.Set<StaffAssignment>().Add(new StaffAssignment
        {
            Id = "sa_s2_a", OrgId = "org_s2", UserId = "usr_s2_sup1", ProjectId = "prj_s2_a",
            AssignedRole = AccountCategories.SiteSupervisor, AssignedByUserId = "usr_s2_pm", IsActive = true, AssignedAt = Now
        });
        db.Set<ProjectMembership>().Add(new ProjectMembership
        {
            Id = "pm_s2_a", ProjectId = "prj_s2_a", UserId = "usr_s2_sup1", OrgId = "org_s2",
            Role = AccountCategories.SiteSupervisor, Status = "Active", CreatedAt = Now
        });
        db.Set<WorkPackage>().Add(new WorkPackage { Id = "wp_s2_a", ProjectId = "prj_s2_a", Code = "WP-01", Title = "WP A", DisplayOrder = 1, CreatedAt = Now });
        db.Set<Milestone>().Add(new Milestone { Id = "ms_s2_a", ProjectId = "prj_s2_a", WorkPackageId = "wp_s2_a", Title = "MS A", SequenceOrder = 1, WeightPercentage = 100, TargetDate = new DateOnly(2027, 1, 1), Status = "InProgress", CreatedAt = Now });
        db.Set<ProjectTask>().Add(new ProjectTask { Id = "tsk_s2_a", ProjectId = "prj_s2_a", MilestoneId = "ms_s2_a", WorkPackageId = "wp_s2_a", TaskCode = "T-A", Title = "Task A", AssignedToUserId = "usr_s2_sup1", Status = "InProgress", PlannedStartDate = new DateOnly(2026, 12, 1), PlannedEndDate = new DateOnly(2026, 12, 20), CreatedAt = Now, UpdatedAt = Now });
        db.Set<FileAsset>().AddRange(
            new FileAsset { Id = "fa_s2_a", ProjectId = "prj_s2_a", OrgId = "org_s2", UploadedByUserId = "usr_s2_pm", ObjectKey = "projects/prj_s2_a/plan.pdf", MimeType = "application/pdf", SizeBytes = 1024, Sha256 = new string('a', 64), AccessClass = "Shared", StorageState = "Active", CreatedAt = Now },
            new FileAsset { Id = "fa_s2_b", ProjectId = "prj_s2_b", OrgId = "org_s2", UploadedByUserId = "usr_s2_pm", ObjectKey = "projects/prj_s2_b/plan.pdf", MimeType = "application/pdf", SizeBytes = 1024, Sha256 = new string('b', 64), AccessClass = "Shared", StorageState = "Active", CreatedAt = Now });
        await db.SaveChangesAsync();
    }

    private static async Task<string> IssueSessionAsync(IServiceProvider services, string userId, string category, string orgId)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
        var familyId = "fam_" + userId + "_" + Guid.NewGuid().ToString("N")[..6];
        db.Set<AuthSession>().Add(new AuthSession
        {
            Id = "ses_" + familyId, UserId = userId, FamilyId = familyId, RefreshTokenHash = "h_" + familyId,
            CreatedAt = Now, ExpiresAt = Now.AddHours(4), FamilyExpiresAt = Now.AddHours(8), ClientLabel = "Test"
        });
        await db.SaveChangesAsync();
        var issuer = scope.ServiceProvider.GetRequiredService<BuildZyncAccessTokenIssuer>();
        return issuer.Issue(new TrustedSessionIdentity(userId, category, AccountStates.Active, familyId, false), Now).Value;
    }

    private static WebApplicationFactory<Program> CreateFactory(string dbName, CapturingOtpSink sink) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnection);
            builder.UseSetting("BuildZync:Session:Issuer", "https://step2.buildzync.test");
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
                services.RemoveAll<IOtpNotificationSink>();
                services.AddSingleton<IOtpNotificationSink>(sink);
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

    private sealed class CapturingOtpSink : IOtpNotificationSink
    {
        public List<(string Email, string FullName, string Role, string Url)> SentInvites { get; } = [];
        public Task DeliverRegistrationOtpAsync(string email, string fullName, string code, DateTimeOffset expiresAt, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DeliverChallengeAsync(string email, string fullName, string code, OtpNotificationKind kind, DateTimeOffset expiresAt, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DeliverStaffInvitationAsync(string email, string fullName, string organisationName, string role, string activationUrl, DateTimeOffset expiresAt, CancellationToken cancellationToken = default)
        {
            SentInvites.Add((email, fullName, role, activationUrl));
            return Task.CompletedTask;
        }
    }
}
