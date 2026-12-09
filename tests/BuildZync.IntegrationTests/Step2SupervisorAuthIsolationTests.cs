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

    [Fact]
    public async Task Supervisor_invitation_with_zero_projects_and_avatar_activates_and_persists_avatar()
    {
        var dbName = "step2_zero_proj_" + Guid.NewGuid().ToString("N");
        var sink = new CapturingOtpSink();
        await using var factory = CreateFactory(dbName, sink);
        using var client = factory.CreateClient();

        await SeedTwoProjectOrgAsync(factory.Services);
        var pmToken = await IssueSessionAsync(factory.Services, "usr_s2_pm", AccountCategories.ContractorPm, "org_s2");

        const string avatarRef = "https://cdn.buildzync.test/avatars/sup-ruwan.jpg";
        var inviteResp = await SendJsonAsync(client, HttpMethod.Post, "/v1/contractor/supervisors/invite", pmToken, new
        {
            fullName = "Ruwan Kumara",
            email = "ruwan.sup@test.lk",
            phoneNumber = "+94771112233",
            role = AccountCategories.SiteSupervisor,
            assignedProjectIds = Array.Empty<string>(),
            scopePreset = "Full Site Execution",
            avatarUrl = avatarRef
        });
        Assert.Equal(HttpStatusCode.OK, inviteResp.StatusCode);
        var inviteJson = await inviteResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(inviteJson.GetProperty("ok").GetBoolean());
        var invitedSupervisor = inviteJson.GetProperty("supervisor");
        Assert.Equal(avatarRef, invitedSupervisor.GetProperty("avatarUrl").GetString());
        Assert.Empty(invitedSupervisor.GetProperty("assignedProjectIds").EnumerateArray());

        Assert.Single(sink.SentInvites);
        var token = sink.SentInvites[0].Url.Split("/staff-invite/", 2)[1].Split('?', 2)[0];

        var acceptResp = await client.PostAsJsonAsync("/v1/auth/supervisor-invitations/accept", new
        {
            token = Uri.UnescapeDataString(token),
            fullName = "Ruwan Kumara",
            phone = "+94771112233",
            password = "StrongPass#2026!"
        });
        Assert.Equal(HttpStatusCode.OK, acceptResp.StatusCode);
        var acceptJson = await acceptResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(acceptJson.GetProperty("ok").GetBoolean());

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
        var createdUser = await db.Users.SingleAsync(u => u.Email == "ruwan.sup@test.lk");
        Assert.Equal(AccountStates.Active, createdUser.AccountState);
        Assert.Equal(avatarRef, createdUser.AvatarUrl);

        var dirResp = await SendAsync(client, HttpMethod.Get, "/v1/contractor/supervisors", pmToken);
        Assert.Equal(HttpStatusCode.OK, dirResp.StatusCode);
        var dirJson = await dirResp.Content.ReadFromJsonAsync<JsonElement>();
        var dirSup = dirJson.GetProperty("supervisors").EnumerateArray()
            .Single(s => s.GetProperty("email").GetString() == "ruwan.sup@test.lk");
        Assert.Equal(avatarRef, dirSup.GetProperty("avatarUrl").GetString());
        Assert.Empty(dirSup.GetProperty("assignedProjectIds").EnumerateArray());
    }

    [Fact]
    public async Task Assigning_wbs_task_to_unassigned_supervisor_grants_project_and_operations_access()
    {
        var dbName = "step2_task_grant_" + Guid.NewGuid().ToString("N");
        var sink = new CapturingOtpSink();
        await using var factory = CreateFactory(dbName, sink);
        using var client = factory.CreateClient();

        await SeedTwoProjectOrgAsync(factory.Services);
        using (var seedScope = factory.Services.CreateScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            db.Set<WorkPackage>().Add(new WorkPackage
            {
                Id = "wp_s2_b", ProjectId = "prj_s2_b", Code = "WP-01", Title = "WP B", DisplayOrder = 1, CreatedAt = Now
            });
            db.Set<Milestone>().Add(new Milestone
            {
                Id = "ms_s2_b", ProjectId = "prj_s2_b", WorkPackageId = "wp_s2_b", Title = "MS B",
                SequenceOrder = 1, WeightPercentage = 100, TargetDate = new DateOnly(2027, 2, 1), Status = "InProgress", CreatedAt = Now
            });
            db.Users.Add(new User
            {
                Id = "usr_s2_sup_unassigned", FullName = "Unassigned Sup", Email = "unassigned.sup@test.lk",
                Phone = "+94774445566", PasswordHash = "x", AccountCategory = AccountCategories.SiteSupervisor,
                AccountState = AccountStates.Active, OrganisationId = "org_s2", RegisteredAt = Now, TokenVersion = 1
            });
            await db.SaveChangesAsync();
        }

        var pmToken = await IssueSessionAsync(factory.Services, "usr_s2_pm", AccountCategories.ContractorPm, "org_s2");
        var supToken = await IssueSessionAsync(factory.Services, "usr_s2_sup_unassigned", AccountCategories.SiteSupervisor, "org_s2");

        // Before task assignment, supervisor sees zero projects and gets 403 on project B operations.
        var initialProjectsResp = await SendAsync(client, HttpMethod.Get, "/v1/contractor/projects", supToken);
        Assert.Equal(HttpStatusCode.OK, initialProjectsResp.StatusCode);
        var initialProjectsJson = await initialProjectsResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Empty(initialProjectsJson.GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(client, HttpMethod.Get, "/v1/supervisor/projects/prj_s2_b/operations", supToken)).StatusCode);

        // PM creates two WBS tasks on project B: one assigned to usr_s2_sup_unassigned and one to usr_s2_sup1.
        var otherTaskResp = await SendJsonAsync(client, HttpMethod.Post, "/v1/contractor/projects/prj_s2_b/tasks", pmToken, new
        {
            milestoneId = "ms_s2_b",
            title = "Other Supervisor Task",
            assignedSupervisorId = "usr_s2_sup1",
            dueDate = "2027-01-20"
        });
        Assert.True(otherTaskResp.IsSuccessStatusCode, await otherTaskResp.Content.ReadAsStringAsync());

        var createTaskResp = await SendJsonAsync(client, HttpMethod.Post, "/v1/contractor/projects/prj_s2_b/tasks", pmToken, new
        {
            milestoneId = "ms_s2_b",
            title = "Pour Foundation Slab",
            description = "Cast C30 footing concrete across grid A-D",
            instructionText = "Verify slump test and cube samples before pour",
            assignedSupervisorId = "usr_s2_sup_unassigned",
            dueDate = "2027-01-15"
        });
        Assert.True(createTaskResp.IsSuccessStatusCode, await createTaskResp.Content.ReadAsStringAsync());

        // Supervisor now automatically has project B in portfolio, workspace, and operations, seeing ONLY their own assigned tasks.
        var afterProjectsResp = await SendAsync(client, HttpMethod.Get, "/v1/contractor/projects", supToken);
        Assert.Equal(HttpStatusCode.OK, afterProjectsResp.StatusCode);
        var afterProjectsJson = await afterProjectsResp.Content.ReadFromJsonAsync<JsonElement>();
        var projectIds = afterProjectsJson.GetProperty("items").EnumerateArray()
            .Select(p => p.GetProperty("id").GetString())
            .ToArray();
        Assert.Contains("prj_s2_b", projectIds);
        var supOpsResp = await SendAsync(client, HttpMethod.Get, "/v1/supervisor/projects/prj_s2_b/operations", supToken);
        Assert.Equal(HttpStatusCode.OK, supOpsResp.StatusCode);
        var supOpsJson = await supOpsResp.Content.ReadFromJsonAsync<JsonElement>();
        var supTasks = supOpsJson.GetProperty("tasks").EnumerateArray().ToList();
        var supTaskTitles = supTasks.Select(t => t.GetProperty("title").GetString()).ToArray();
        Assert.Contains("Pour Foundation Slab", supTaskTitles);
        Assert.DoesNotContain("Other Supervisor Task", supTaskTitles);
        var assignedTask = supTasks.Single(t => t.GetProperty("title").GetString() == "Pour Foundation Slab");
        Assert.Equal("Cast C30 footing concrete across grid A-D", assignedTask.GetProperty("description").GetString());
        Assert.Equal("Verify slump test and cube samples before pour", assignedTask.GetProperty("instructionText").GetString());

        using var verifyScope = factory.Services.CreateScope();
        var workspace = verifyScope.ServiceProvider.GetRequiredService<IContractorRegistrationWorkspace>();
        var assignedIds = await workspace.FindAssignedProjectIdsAsync("usr_s2_sup_unassigned", "org_s2");
        Assert.Contains("prj_s2_b", assignedIds);

        // Project workspace endpoint also scopes tasks to the assigned supervisor only
        var wsResp = await SendAsync(client, HttpMethod.Get, "/v1/contractor/projects/prj_s2_b", supToken);
        Assert.Equal(HttpStatusCode.OK, wsResp.StatusCode);
        var wsJson = await wsResp.Content.ReadFromJsonAsync<JsonElement>();
        var wsTasks = wsJson.GetProperty("tasks").EnumerateArray().ToList();
        var wsTaskTitles = wsTasks.Select(t => t.GetProperty("title").GetString()).ToArray();
        Assert.Contains("Pour Foundation Slab", wsTaskTitles);
        Assert.DoesNotContain("Other Supervisor Task", wsTaskTitles);
        var wsAssignedTask = wsTasks.Single(t => t.GetProperty("title").GetString() == "Pour Foundation Slab");
        Assert.Equal("Verify slump test and cube samples before pour", wsAssignedTask.GetProperty("instructionText").GetString());
    }

    [Fact]
    public async Task Supervisor_directory_deduplicates_same_email_across_active_and_pending_invites()
    {
        var dbName = "step2_dedup_" + Guid.NewGuid().ToString("N");
        var sink = new CapturingOtpSink();
        await using var factory = CreateFactory(dbName, sink);
        using var client = factory.CreateClient();

        await SeedTwoProjectOrgAsync(factory.Services);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            db.Users.Add(new User
            {
                Id = "usr_s2_dup",
                FullName = "Dup Active Sup",
                Email = "dup.sup@test.lk",
                Phone = "+94775551122",
                PasswordHash = "x",
                AccountCategory = AccountCategories.SiteSupervisor,
                AccountState = AccountStates.Active,
                OrganisationId = "org_s2",
                RegisteredAt = Now,
                TokenVersion = 1
            });
            db.Set<StaffInvitation>().Add(new StaffInvitation
            {
                Id = "sinv_stale_dup",
                OrgId = "org_s2",
                InvitedByUserId = "usr_s2_pm",
                Email = "dup.sup@test.lk",
                Phone = "+94775551122",
                Role = AccountCategories.SiteSupervisor,
                FullName = "Dup Active Sup",
                Status = "Pending",
                ExpiresAt = Now.AddDays(5),
                CreatedAt = Now.AddDays(-1),
                InviteTokenHash = "hash_dup_1",
                AssignedProjectIdsJson = "[]"
            });
            db.Set<StaffInvitation>().Add(new StaffInvitation
            {
                Id = "sinv_pending_only_1",
                OrgId = "org_s2",
                InvitedByUserId = "usr_s2_pm",
                Email = "pending.only@test.lk",
                Phone = "+94775553344",
                Role = AccountCategories.SiteSupervisor,
                FullName = "Pending Only",
                Status = "Pending",
                ExpiresAt = Now.AddDays(6),
                CreatedAt = Now.AddHours(-2),
                InviteTokenHash = "hash_po_1",
                AssignedProjectIdsJson = "[]"
            });
            db.Set<StaffInvitation>().Add(new StaffInvitation
            {
                Id = "sinv_pending_only_2",
                OrgId = "org_s2",
                InvitedByUserId = "usr_s2_pm",
                Email = "pending.only@test.lk",
                Phone = "+94775553344",
                Role = AccountCategories.SiteSupervisor,
                FullName = "Pending Only",
                Status = "Pending",
                ExpiresAt = Now.AddDays(5),
                CreatedAt = Now.AddDays(-2),
                InviteTokenHash = "hash_po_2",
                AssignedProjectIdsJson = "[]"
            });
            await db.SaveChangesAsync();
        }

        var pmToken = await IssueSessionAsync(factory.Services, "usr_s2_pm", AccountCategories.ContractorPm, "org_s2");

        foreach (var endpoint in new[] { "/v1/contractor/supervisors", "/v1/contractor/staff" })
        {
            var resp = await SendAsync(client, HttpMethod.Get, endpoint, pmToken);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var json = await resp.Content.ReadFromJsonAsync<JsonElement>();
            var list = json.GetProperty("supervisors").EnumerateArray().ToList();

            var dupMatches = list.Where(s => string.Equals(s.GetProperty("email").GetString(), "dup.sup@test.lk", StringComparison.OrdinalIgnoreCase)).ToList();
            Assert.Single(dupMatches);
            Assert.Equal("Active", dupMatches[0].GetProperty("status").GetString());

            var pendingMatches = list.Where(s => string.Equals(s.GetProperty("email").GetString(), "pending.only@test.lk", StringComparison.OrdinalIgnoreCase)).ToList();
            Assert.Single(pendingMatches);
        }

        // Duplicate invite for existing pending email must also fail with 409 Conflict
        var dupInviteResp = await SendJsonAsync(client, HttpMethod.Post, "/v1/contractor/staff/invitations", pmToken, new
        {
            fullName = "Pending Only",
            email = "pending.only@test.lk",
            role = "SiteSupervisor",
            assignedProjectIds = Array.Empty<string>()
        });
        Assert.Equal(HttpStatusCode.Conflict, dupInviteResp.StatusCode);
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
