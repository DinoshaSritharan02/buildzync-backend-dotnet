using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Shared;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BuildZync.IntegrationTests;

public sealed class Step3PlanningProgressAndReportsTests
{
    private const string ModelOnlyConnection =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public void ProjectProgressCalculator_weights_milestones_prevents_inflation_and_has_zero_empty_fallback()
    {
        var ms1 = new Milestone
        {
            Id = "ms_1", ProjectId = "prj_calc", WorkPackageId = "wp_1", Title = "Substructure", SequenceOrder = 1,
            WeightPercentage = 25m, TargetDate = new DateOnly(2027, 2, 1), Status = "InProgress", CreatedAt = Now
        };
        var ms2 = new Milestone
        {
            Id = "ms_2", ProjectId = "prj_calc", WorkPackageId = "wp_1", Title = "Superstructure", SequenceOrder = 2,
            WeightPercentage = 75m, TargetDate = new DateOnly(2027, 6, 1), Status = "Planned", CreatedAt = Now
        };

        var emptyResult = ProjectProgressCalculator.Compute("Active", [ms1, ms2], []);
        Assert.Equal(0.0, emptyResult.ReportedProgress);
        Assert.Equal(0.0, emptyResult.AcceptedProgress);

        var t1 = new ProjectTask
        {
            Id = "t1", ProjectId = "prj_calc", MilestoneId = "ms_1", WorkPackageId = "wp_1",
            TaskCode = "T1", Title = "Footing", Status = "Accepted", CompletionPct = 100,
            PublishedToOwner = true, OwnerAccepted = true, PlannedStartDate = new DateOnly(2026, 12, 1),
            PlannedEndDate = new DateOnly(2026, 12, 10), CreatedAt = Now, UpdatedAt = Now
        };
        var t2 = new ProjectTask
        {
            Id = "t2", ProjectId = "prj_calc", MilestoneId = "ms_1", WorkPackageId = "wp_1",
            TaskCode = "T2", Title = "Plinth", Status = "InProgress", CompletionPct = 60,
            PublishedToOwner = false, OwnerAccepted = false, PlannedStartDate = new DateOnly(2026, 12, 11),
            PlannedEndDate = new DateOnly(2026, 12, 20), CreatedAt = Now, UpdatedAt = Now
        };
        var t3 = new ProjectTask
        {
            Id = "t3", ProjectId = "prj_calc", MilestoneId = "ms_2", WorkPackageId = "wp_1",
            TaskCode = "T3", Title = "Columns", Status = "NotStarted", CompletionPct = 0,
            PublishedToOwner = false, OwnerAccepted = false, PlannedStartDate = new DateOnly(2027, 1, 1),
            PlannedEndDate = new DateOnly(2027, 2, 1), CreatedAt = Now, UpdatedAt = Now
        };

        var ownerView = ProjectProgressCalculator.Compute("Active", [ms1, ms2], [t1, t2, t3], ownerPublishedOnly: true);
        Assert.Equal(12.5, ownerView.ReportedProgress);
        Assert.Equal(0.125, ownerView.ReportedFraction);
        Assert.Equal(12.5, ownerView.AcceptedProgress);
        Assert.Equal(50.0, ownerView.ByMilestone["ms_1"].ReportedProgress);

        var pmView = ProjectProgressCalculator.Compute("Active", [ms1, ms2], [t1, t2, t3], ownerPublishedOnly: false);
        Assert.Equal(20.0, pmView.ReportedProgress);
        Assert.Equal(12.5, pmView.AcceptedProgress);
        Assert.Equal(80.0, pmView.ByMilestone["ms_1"].ReportedProgress);
    }

    [Fact]
    public async Task Owner_progress_fractions_clients_empty_fallback_and_milestone_signoff_gate_hold_end_to_end()
    {
        var dbName = "step3_e2e_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName);
        await SeedWorkspaceAsync(factory.Services);

        var ownerToken = await IssueSessionAsync(factory.Services, "usr_s3_owner", AccountCategories.ProjectOwner);
        var pmToken = await IssueSessionAsync(factory.Services, "usr_s3_pm", AccountCategories.ContractorPm);

        using var client = factory.CreateClient();

        // 1. Brand-new project with 0 tasks in Contractor Clients returns 0% / 0% (no 30%/20% hardcoded fallback)
        var clientsResp = await SendAsync(client, HttpMethod.Get, "/v1/contractor/clients", pmToken);
        Assert.Equal(HttpStatusCode.OK, clientsResp.StatusCode);
        var clientsJson = await clientsResp.Content.ReadFromJsonAsync<JsonElement>();
        var clientProjects = clientsJson.GetProperty("items")[0].GetProperty("projects");
        var emptyProj = clientProjects.EnumerateArray().First(p => p.GetProperty("id").GetString() == "prj_s3_empty");
        Assert.Equal(0, emptyProj.GetProperty("reportedProgressPercent").GetInt32());
        Assert.Equal(0, emptyProj.GetProperty("acceptedProgressPercent").GetInt32());

        // 2. Owner workspace reports exact 1.0% as reportedProgressFraction=0.01 (fixing 1.0% -> 100% scale bug)
        var wsResp = await SendAsync(client, HttpMethod.Get, "/v1/owner/projects/prj_s3_main/workspace", ownerToken);
        Assert.Equal(HttpStatusCode.OK, wsResp.StatusCode);
        var wsJson = await wsResp.Content.ReadFromJsonAsync<JsonElement>();
        var projDto = wsJson.GetProperty("project");
        Assert.Equal(1.0, projDto.GetProperty("reportedProgress").GetDouble());
        Assert.Equal(0.01, projDto.GetProperty("reportedProgressFraction").GetDouble());
        Assert.Equal(0.0, projDto.GetProperty("acceptedProgressFraction").GetDouble());

        // 3. Owner cannot accept milestone quality while an unpublished task exists under that milestone (409)
        var acceptMsEarly = await SendAsync(client, HttpMethod.Post, "/v1/owner/projects/prj_s3_main/milestones/ms_s3_1/accept-quality", ownerToken);
        Assert.Equal(HttpStatusCode.Conflict, acceptMsEarly.StatusCode);

        // 4. Owner cannot accept flagged task or incomplete task (<100%)
        var acceptFlagged = await SendAsync(client, HttpMethod.Post, "/v1/owner/projects/prj_s3_main/tasks/tsk_s3_flagged/accept", ownerToken);
        Assert.Equal(HttpStatusCode.Conflict, acceptFlagged.StatusCode);

        var acceptPartial = await SendAsync(client, HttpMethod.Post, "/v1/owner/projects/prj_s3_main/tasks/tsk_s3_partial/accept", ownerToken);
        Assert.Equal(HttpStatusCode.Conflict, acceptPartial.StatusCode);
    }

    [Fact]
    public async Task Wbs_pending_milestone_and_task_are_editable_only_before_work_starts()
    {
        var dbName = "step3_wbs_edit_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName);
        await SeedWorkspaceAsync(factory.Services);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            db.Users.Add(new User
            {
                Id = "usr_s3_sup", FullName = "Supervisor Three", Email = "sup3@test.lk", Phone = "+94771000003",
                PasswordHash = "x", AccountCategory = AccountCategories.SiteSupervisor, AccountState = AccountStates.Active,
                OrganisationId = "org_s3", RegisteredAt = Now, TokenVersion = 1
            });
            db.Set<StaffAssignment>().Add(new StaffAssignment
            {
                Id = "sa_s3_1", ProjectId = "prj_s3_main", UserId = "usr_s3_sup", OrgId = "org_s3",
                AssignedRole = "SiteSupervisor", IsActive = true, AssignedByUserId = "usr_s3_pm", AssignedAt = Now
            });
            await db.SaveChangesAsync();
        }

        var pmToken = await IssueSessionAsync(factory.Services, "usr_s3_pm", AccountCategories.ContractorPm);
        var supToken = await IssueSessionAsync(factory.Services, "usr_s3_sup", AccountCategories.SiteSupervisor);
        using var client = factory.CreateClient();

        // 1. Create a Pending milestone and a NotStarted task under it
        var createMsResp = await SendAsync(client, HttpMethod.Post, "/v1/contractor/projects/prj_s3_main/milestones", pmToken, new
        {
            title = "Roof Structure Initial",
            phaseName = "Roofing",
            targetCompletionDate = "2027-07-01"
        });
        Assert.Equal(HttpStatusCode.Created, createMsResp.StatusCode);
        var msId = (await createMsResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;

        var createTaskResp = await SendAsync(client, HttpMethod.Post, "/v1/contractor/projects/prj_s3_main/tasks", pmToken, new
        {
            milestoneId = msId,
            title = "Install Steel Trusses",
            description = "Initial truss scope",
            assignedSupervisorId = "usr_s3_sup",
            dueDate = "2027-06-15"
        });
        Assert.Equal(HttpStatusCode.Created, createTaskResp.StatusCode);
        var taskId = (await createTaskResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;

        // 2. While Pending / NotStarted, PM can edit both milestone and task
        var patchMsOk = await SendAsync(client, HttpMethod.Patch, $"/v1/contractor/projects/prj_s3_main/milestones/{msId}", pmToken, new
        {
            title = "Roof Structure Revised",
            phaseName = "Roofing",
            targetCompletionDate = "2027-07-15"
        });
        Assert.Equal(HttpStatusCode.OK, patchMsOk.StatusCode);
        var patchedMsJson = await patchMsOk.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Roof Structure Revised", patchedMsJson.GetProperty("title").GetString());
        Assert.Equal("2027-07-15", patchedMsJson.GetProperty("targetCompletionDate").GetString());

        var patchTaskOk = await SendAsync(client, HttpMethod.Patch, $"/v1/contractor/projects/prj_s3_main/tasks/{taskId}", pmToken, new
        {
            title = "Install Steel Trusses v2",
            description = "Galvanized C-channel trusses",
            assignedSupervisorId = "usr_s3_sup",
            dueDate = "2027-06-20"
        });
        Assert.Equal(HttpStatusCode.OK, patchTaskOk.StatusCode);
        var patchedTaskJson = await patchTaskOk.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Install Steel Trusses v2", patchedTaskJson.GetProperty("title").GetString());

        // 3. Supervisor starts work -> task & parent milestone leave Pending
        var ackResp = await SendAsync(client, HttpMethod.Post, $"/v1/supervisor/projects/prj_s3_main/tasks/{taskId}/acknowledge", supToken);
        Assert.Equal(HttpStatusCode.OK, ackResp.StatusCode);

        // 4. Once work has started, editing either the task or milestone is rejected (409 Conflict)
        var patchTaskLocked = await SendAsync(client, HttpMethod.Patch, $"/v1/contractor/projects/prj_s3_main/tasks/{taskId}", pmToken, new
        {
            title = "Should Fail After Work Started"
        });
        Assert.Equal(HttpStatusCode.Conflict, patchTaskLocked.StatusCode);

        var patchMsLocked = await SendAsync(client, HttpMethod.Patch, $"/v1/contractor/projects/prj_s3_main/milestones/{msId}", pmToken, new
        {
            title = "Should Fail After Task Started"
        });
        Assert.Equal(HttpStatusCode.Conflict, patchMsLocked.StatusCode);
    }

    private static async Task SeedWorkspaceAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
        db.Users.AddRange(
            new User { Id = "usr_s3_owner", FullName = "Owner Three", Email = "own3@test.lk", Phone = "+94771000001", PasswordHash = "x", AccountCategory = AccountCategories.ProjectOwner, AccountState = AccountStates.Active, RegisteredAt = Now, TokenVersion = 1 },
            new User { Id = "usr_s3_pm", FullName = "PM Three", Email = "pm3@test.lk", Phone = "+94771000002", PasswordHash = "x", AccountCategory = AccountCategories.ContractorPm, AccountState = AccountStates.Active, OrganisationId = "org_s3", RegisteredAt = Now, TokenVersion = 1 });
        db.Organisations.Add(new Organisation
        {
            Id = "org_s3", OwnerPmUserId = "usr_s3_pm", LegalName = "S3 Builders", TradingName = "S3 Builders",
            BusinessRegNo = "BRN-S3", CidaGrade = "C1", LocationSummary = "Colombo", HeadOfficeAddress = "Colombo",
            ServiceCategories = ["Residential"], ServiceDistricts = ["Colombo"], VerificationState = "Verified",
            AccountStatus = "Active", CreatedAt = Now
        });
        db.Projects.AddRange(
            new Project { Id = "prj_s3_empty", Title = "Empty Active Site", ProjectCode = "PRJ-S3E", ProjectType = "Villa", Location = "A", District = "Colombo", Status = "Active", OwnerUserId = "usr_s3_owner", AwardedContractorOrgId = "org_s3", CreatedAt = Now, UpdatedAt = Now },
            new Project { Id = "prj_s3_main", Title = "Main Step3 Site", ProjectCode = "PRJ-S3M", ProjectType = "Villa", Location = "B", District = "Colombo", Status = "Active", OwnerUserId = "usr_s3_owner", AwardedContractorOrgId = "org_s3", CreatedAt = Now, UpdatedAt = Now });
        db.Set<WorkPackage>().Add(new WorkPackage { Id = "wp_s3", ProjectId = "prj_s3_main", Code = "WP-1", Title = "Substructure", DisplayOrder = 1, CreatedAt = Now });
        db.Set<Milestone>().AddRange(
            new Milestone { Id = "ms_s3_1", ProjectId = "prj_s3_main", WorkPackageId = "wp_s3", Title = "M1", SequenceOrder = 1, WeightPercentage = 100m, TargetDate = new DateOnly(2027, 2, 1), Status = "InProgress", CreatedAt = Now });

        // 10 tasks in MS1: tsk_s3_partial has 10% published => 10 / 10 = 1.0% overall reportedProgress
        db.Set<ProjectTask>().AddRange(
            new ProjectTask { Id = "tsk_s3_partial", ProjectId = "prj_s3_main", MilestoneId = "ms_s3_1", WorkPackageId = "wp_s3", TaskCode = "T-01", Title = "Partial", Status = "Published", CompletionPct = 10, PublishedToOwner = true, OwnerAccepted = false, OwnerIssueStatus = "None", PlannedStartDate = new DateOnly(2026, 12, 1), PlannedEndDate = new DateOnly(2026, 12, 15), CreatedAt = Now, UpdatedAt = Now },
            new ProjectTask { Id = "tsk_s3_flagged", ProjectId = "prj_s3_main", MilestoneId = "ms_s3_1", WorkPackageId = "wp_s3", TaskCode = "T-02", Title = "Flagged", Status = "FlaggedIssue", CompletionPct = 0, PublishedToOwner = true, OwnerAccepted = false, OwnerIssueStatus = "Flagged", PlannedStartDate = new DateOnly(2026, 12, 1), PlannedEndDate = new DateOnly(2026, 12, 15), CreatedAt = Now, UpdatedAt = Now });
        for (var i = 3; i <= 10; i++)
        {
            db.Set<ProjectTask>().Add(new ProjectTask
            {
                Id = $"tsk_s3_unpub_{i}", ProjectId = "prj_s3_main", MilestoneId = "ms_s3_1", WorkPackageId = "wp_s3",
                TaskCode = $"T-{i:00}", Title = $"Task {i}", Status = "NotStarted", CompletionPct = 0,
                PublishedToOwner = false, OwnerAccepted = false, OwnerIssueStatus = "None",
                PlannedStartDate = new DateOnly(2026, 12, 1), PlannedEndDate = new DateOnly(2026, 12, 20), CreatedAt = Now, UpdatedAt = Now
            });
        }
        await db.SaveChangesAsync();
    }

    private static async Task<string> IssueSessionAsync(IServiceProvider services, string userId, string category)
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

    private static WebApplicationFactory<Program> CreateFactory(string dbName) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnection);
            builder.UseSetting("BuildZync:Session:Issuer", "https://step3.buildzync.test");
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

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string url, string token, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }
        return client.SendAsync(req);
    }
}
