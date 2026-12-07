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
using BuildZync.Domain.Modules.Tender;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BuildZync.IntegrationTests;

public sealed class Step7HandoverAndFullLifecycleE2eTests
{
    private const string ModelOnlyConnection =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public async Task End_to_end_draft_to_handover_closure_post_closure_immutability_and_dlp_release()
    {
        var dbName = "step7_e2e_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName);
        await SeedActorsAsync(factory.Services);

        var ownerToken = await IssueSessionAsync(factory.Services, "usr_s7_owner", AccountCategories.ProjectOwner);
        var pmToken = await IssueSessionAsync(factory.Services, "usr_s7_pm", AccountCategories.ContractorPm);
        var supToken = await IssueSessionAsync(factory.Services, "usr_s7_sup", AccountCategories.SiteSupervisor);

        using var client = factory.CreateClient();

        // 1. Draft -> Tender -> Quotation -> Dual Agreement Signature -> Active Project Initialized
        using var createProjRes = await SendJsonAsync(client, HttpMethod.Post, "/v1/owner/projects", ownerToken, new
        {
            title = "Nawala Turnkey Residence",
            district = "Colombo",
            location = "No 45 Nawala Rd",
            projectType = "Residential"
        });
        var createProjBody = await createProjRes.Content.ReadAsStringAsync();
        Assert.True(createProjRes.StatusCode == HttpStatusCode.Created, createProjBody);
        var projectId = JsonDocument.Parse(createProjBody).RootElement.GetProperty("projectId").GetString()!;

        using var tenderRes = await SendJsonAsync(client, HttpMethod.Post, $"/v1/owner/projects/{projectId}/tenders", ownerToken, new
        {
            mode = "DirectQuotation",
            contractorOrgIds = new[] { "org_s7" },
            submissionDeadline = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(10)).ToString("yyyy-MM-dd")
        });
        var tenderBody = await tenderRes.Content.ReadAsStringAsync();
        Assert.True(tenderRes.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created, $"Tender failed ({tenderRes.StatusCode}): {tenderBody}");
        var tenderJson = JsonDocument.Parse(tenderBody).RootElement;
        var roundId = tenderJson.GetProperty("tenderRoundId").GetString()!;
        var invId = tenderJson.GetProperty("invitations")[0].GetProperty("invitationId").GetString()!;

        using var quoteRes = await SendJsonAsync(client, HttpMethod.Post, $"/v1/contractor/tenders/{invId}/quotes", pmToken, new
        {
            proposedDurationMonths = 6,
            paymentTermsText = "Milestone Valuation",
            validityDays = 30,
            proposedStartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(7)).ToString("yyyy-MM-dd"),
            estimatedCompletionDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(187)).ToString("yyyy-MM-dd"),
            boqLines = new[]
            {
                new { itemCode = "01", description = "Complete Turnkey Build", unit = "ls", quantity = "1", rateMinorUnits = "100000000", amountMinorUnits = "100000000", isOptional = false, sortOrder = 1 }
            }
        });
        var quoteBody = await quoteRes.Content.ReadAsStringAsync();
        Assert.True(quoteRes.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created, $"Quote failed ({quoteRes.StatusCode}): {quoteBody}");
        var quoteJson = JsonDocument.Parse(quoteBody).RootElement;
        var quoteId = quoteJson.GetProperty("quotationId").GetString()!;
        var etag = quoteJson.GetProperty("eTag").GetString()!;

        var submitReq = new HttpRequestMessage(HttpMethod.Post, $"/v1/contractor/quotations/{quoteId}/submit");
        submitReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pmToken);
        submitReq.Headers.TryAddWithoutValidation("If-Match", etag);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(submitReq)).StatusCode);

        using var selectRes = await SendJsonAsync(client, HttpMethod.Post, $"/v1/owner/projects/{projectId}/tenders/{roundId}/quotes/{quoteId}/select", ownerToken, new
        {
            quotationVersion = 1,
            agreedContractSumMinorUnits = 100_000_000L
        });
        var selectBody = await selectRes.Content.ReadAsStringAsync();
        Assert.True(selectRes.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created, $"Select failed ({selectRes.StatusCode}): {selectBody}");
        var selectJson = JsonDocument.Parse(selectBody).RootElement;
        var agreementId = selectJson.GetProperty("agreementId").GetString()!;
        var fp = selectJson.GetProperty("fingerprint").GetString()!;

        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Post, $"/v1/owner/agreements/{agreementId}/sign", ownerToken, new { expectedVersion = 1, expectedFingerprint = fp })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Post, $"/v1/contractor/agreements/{agreementId}/sign", pmToken, new { expectedVersion = 1, expectedFingerprint = fp })).StatusCode);

        // Assign supervisor directly to this project & read the BOQ-seeded Milestone
        string msId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var proj = await db.Projects.AsNoTracking().SingleAsync(p => p.Id == projectId);
            Assert.Equal("ACTIVE", proj.Status.ToUpperInvariant());
            Assert.Equal(100_000_000L, proj.ApprovedContractMinorUnits);

            msId = await db.Set<Milestone>().AsNoTracking()
                .Where(m => m.ProjectId == projectId)
                .Select(m => m.Id)
                .SingleAsync();

            db.Set<StaffAssignment>().Add(new StaffAssignment
            {
                Id = "sa_s7_" + Guid.NewGuid().ToString("N")[..8],
                ProjectId = projectId,
                UserId = "usr_s7_sup",
                OrgId = "org_s7",
                AssignedRole = AccountCategories.SiteSupervisor,
                AssignedByUserId = "usr_s7_pm",
                IsActive = true,
                AssignedAt = Now
            });
            await db.SaveChangesAsync();
        }

        // 2. WBS Task Execution against BOQ-seeded Milestone -> Supervisor Submit Completion -> PM Publish -> Owner Accept
        using var taskRes = await SendJsonAsync(client, HttpMethod.Post, $"/v1/contractor/projects/{projectId}/tasks", pmToken, new
        {
            milestoneId = msId,
            title = "Structural & Finishing Works",
            assignedSupervisorId = "usr_s7_sup"
        });
        Assert.Equal(HttpStatusCode.Created, taskRes.StatusCode);
        var taskId = (await taskRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;

        using var supCompRes = await SendJsonAsync(client, HttpMethod.Post, $"/v1/supervisor/projects/{projectId}/tasks/{taskId}/submit-completion", supToken, new
        {
            photos = new[] { "/v1/files/s7_comp_1.jpg" },
            completionNotes = "All works completed and cleaned."
        });
        Assert.Equal(HttpStatusCode.OK, supCompRes.StatusCode);

        using var pubTaskRes = await SendAsync(client, HttpMethod.Post, $"/v1/contractor/projects/{projectId}/wbs/tasks/{taskId}/publish", pmToken);
        Assert.Equal(HttpStatusCode.OK, pubTaskRes.StatusCode);

        using var accTaskRes = await SendAsync(client, HttpMethod.Post, $"/v1/owner/projects/{projectId}/tasks/{taskId}/accept", ownerToken);
        Assert.Equal(HttpStatusCode.OK, accTaskRes.StatusCode);

        using var accMsRes = await SendAsync(client, HttpMethod.Post, $"/v1/owner/projects/{projectId}/milestones/{msId}/accept-quality", ownerToken);
        Assert.Equal(HttpStatusCode.OK, accMsRes.StatusCode);

        // 3. Milestone Claim -> Approve -> Bank Remittance (95% Net) -> Reconciled (5% Retention Held)
        using var claimRes = await SendJsonAsync(client, HttpMethod.Post, $"/v1/contractor/projects/{projectId}/claims", pmToken, new
        {
            title = "Final Milestone Claim",
            milestoneId = msId,
            plannedBaseCostLkr = 1_000_000L
        });
        Assert.Equal(HttpStatusCode.Created, claimRes.StatusCode);
        var claimId = (await claimRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;

        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Post, $"/v1/owner/projects/{projectId}/claims/{claimId}/approve", ownerToken, new { })).StatusCode);

        using var payRes = await SendJsonAsync(client, HttpMethod.Post, $"/v1/owner/projects/{projectId}/payments", ownerToken, new
        {
            claimId,
            amountPaidMinorUnits = 95_000_000L,
            paymentMethod = "BankTransfer",
            bankName = "BOC",
            paymentRef = "S7-TXN-950K"
        });
        Assert.Equal(HttpStatusCode.Created, payRes.StatusCode);
        var payId = (await payRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;

        // Owner CANNOT accept handover while payment is still PaidSent (unreconciled) -> 409/404 before handover published
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Post, $"/v1/contractor/projects/{projectId}/handover/package", pmToken, new { action = "save", notes = "Initial draft" })).StatusCode);

        // Owner cannot accept Draft handover -> 409 HND_NOT_PUBLISHED
        using var draftAckRes = await SendAsync(client, HttpMethod.Post, $"/v1/owner/projects/{projectId}/handover/acknowledge", ownerToken);
        Assert.Equal(HttpStatusCode.Conflict, draftAckRes.StatusCode);

        // Publish Handover -> Project enters HANDOVER -> Owner cannot accept while PaidSent unreconciled -> 409 HND_OUTSTANDING_CLAIMS
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Post, $"/v1/contractor/projects/{projectId}/handover/package", pmToken, new { action = "publish", notes = "Ready for review" })).StatusCode);
        using var unpaidAckRes = await SendAsync(client, HttpMethod.Post, $"/v1/owner/projects/{projectId}/handover/acknowledge", ownerToken);
        Assert.Equal(HttpStatusCode.Conflict, unpaidAckRes.StatusCode);

        // Contractor verifies payment -> PaidAcknowledged (5% = 50,000 LKR held for 12-month DLP)
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Post, $"/v1/contractor/payments/{payId}/verify", pmToken, new { actualAmountLkr = 950_000L })).StatusCode);

        // 4. Owner returns handover for minor snag -> PM opens correction (v2.0) -> Re-publishes -> Owner Acknowledges (COMPLETED!)
        using var returnRes = await SendJsonAsync(client, HttpMethod.Post, $"/v1/owner/projects/{projectId}/handover/return-rectification", ownerToken, new
        {
            returnReason = "Attach municipal Certificate of Conformity (COC) PDF."
        });
        Assert.Equal(HttpStatusCode.OK, returnRes.StatusCode);

        using var openCorrRes = await SendJsonAsync(client, HttpMethod.Post, $"/v1/contractor/projects/{projectId}/handover/package", pmToken, new { action = "openCorrection" });
        Assert.Equal(HttpStatusCode.OK, openCorrRes.StatusCode);
        using (var corrDoc = JsonDocument.Parse(await openCorrRes.Content.ReadAsStringAsync()))
        {
            Assert.Equal("v2.0", corrDoc.RootElement.GetProperty("packages")[0].GetProperty("version").GetString());
            Assert.Equal("Draft", corrDoc.RootElement.GetProperty("packages")[0].GetProperty("status").GetString());
        }

        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Post, $"/v1/contractor/projects/{projectId}/handover/package", pmToken, new { action = "publish", notes = "v2.0 with COC" })).StatusCode);

        using var finalAckRes = await SendAsync(client, HttpMethod.Post, $"/v1/owner/projects/{projectId}/handover/acknowledge", ownerToken);
        var finalAckBody = await finalAckRes.Content.ReadAsStringAsync();
        Assert.True(finalAckRes.StatusCode == HttpStatusCode.OK, $"Final Ack failed ({finalAckRes.StatusCode}): {finalAckBody}");

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var closedProject = await db.Projects.AsNoTracking().SingleAsync(p => p.Id == projectId);
            var closedHandover = await db.Set<DigitalHandover>().AsNoTracking().SingleAsync(h => h.ProjectId == projectId);
            Assert.Equal("COMPLETED", closedProject.Status);
            Assert.Equal("Accepted", closedHandover.Status);
            Assert.True(closedHandover.IsFinalLocked);
            Assert.True(closedHandover.FinalPaymentCleared);
        }

        // 5. Post-Closure Immutability: WBS, Variation, Return-Handover, and Double-Accept all blocked with 409 Conflict!
        Assert.Equal(HttpStatusCode.Conflict, (await SendJsonAsync(client, HttpMethod.Post, $"/v1/contractor/projects/{projectId}/milestones", pmToken, new { title = "Post Closure MS", weightPercentage = 10 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await SendJsonAsync(client, HttpMethod.Post, $"/v1/contractor/projects/{projectId}/variations", pmToken, new { title = "Late VO", costImpactLkr = 1000L, scheduleDays = 1, justification = "Late" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await SendJsonAsync(client, HttpMethod.Post, $"/v1/owner/projects/{projectId}/handover/return-rectification", ownerToken, new { returnReason = "Too late" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(client, HttpMethod.Post, $"/v1/owner/projects/{projectId}/handover/acknowledge", ownerToken)).StatusCode);

        // 6. DLP Retention Release Claim: blocked before 12 months -> permitted once 12-month DLP elapses!
        using var earlyRetRes = await SendJsonAsync(client, HttpMethod.Post, $"/v1/contractor/projects/{projectId}/claims", pmToken, new
        {
            title = "Retention Release Premature",
            claimCategory = "RetentionRelease",
            plannedBaseCostLkr = 50_000L
        });
        Assert.Equal(HttpStatusCode.Conflict, earlyRetRes.StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var handoverRow = await db.Set<DigitalHandover>().SingleAsync(h => h.ProjectId == projectId);
            handoverRow.AcceptedByOwnerAt = Now.AddMonths(-13);
            await db.SaveChangesAsync();
        }

        using var matureRetRes = await SendJsonAsync(client, HttpMethod.Post, $"/v1/contractor/projects/{projectId}/claims", pmToken, new
        {
            title = "Final DLP Retention Release",
            claimCategory = "RetentionRelease",
            plannedBaseCostLkr = 50_000L
        });
        Assert.Equal(HttpStatusCode.Created, matureRetRes.StatusCode);
    }

    private static async Task SeedActorsAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();

        db.Users.AddRange(
            new User { Id = "usr_s7_owner", FullName = "Owner Seven", Email = "own7@test.lk", Phone = "+94777000001", PasswordHash = "x", AccountCategory = AccountCategories.ProjectOwner, AccountState = AccountStates.Active, RegisteredAt = Now, TokenVersion = 1 },
            new User { Id = "usr_s7_pm", FullName = "PM Seven", Email = "pm7@test.lk", Phone = "+94777000002", PasswordHash = "x", AccountCategory = AccountCategories.ContractorPm, AccountState = AccountStates.Active, OrganisationId = "org_s7", RegisteredAt = Now, TokenVersion = 1 },
            new User { Id = "usr_s7_sup", FullName = "Supervisor Seven", Email = "sup7@test.lk", Phone = "+94777000003", PasswordHash = "x", AccountCategory = AccountCategories.SiteSupervisor, AccountState = AccountStates.Active, OrganisationId = "org_s7", RegisteredAt = Now, TokenVersion = 1 });

        db.Organisations.Add(new Organisation
        {
            Id = "org_s7",
            OwnerPmUserId = "usr_s7_pm",
            LegalName = "Step7 Turnkey Builders (Pvt) Ltd",
            TradingName = "Step7 Turnkey Builders",
            BusinessRegNo = "BRN-7001",
            CidaGrade = "C1",
            LocationSummary = "Colombo",
            HeadOfficeAddress = "Colombo",
            ServiceCategories = ["Residential"],
            ServiceDistricts = ["Colombo"],
            VerificationState = "Verified",
            AccountStatus = "Active",
            CreatedAt = Now
        });

        db.Set<OrganisationMembership>().AddRange(
            new OrganisationMembership
            {
                Id = "mem_s7_pm",
                OrgId = "org_s7",
                UserId = "usr_s7_pm",
                MembershipRole = AccountCategories.ContractorPm,
                Status = "Active",
                JoinedAt = Now,
                CreatedAt = Now
            },
            new OrganisationMembership
            {
                Id = "mem_s7_sup",
                OrgId = "org_s7",
                UserId = "usr_s7_sup",
                MembershipRole = AccountCategories.SiteSupervisor,
                Status = "Active",
                JoinedAt = Now,
                CreatedAt = Now
            });

        await db.SaveChangesAsync();
    }

    private static async Task<string> IssueSessionAsync(IServiceProvider services, string userId, string category)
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
            CreatedAt = Now,
            ExpiresAt = Now.AddHours(4),
            FamilyExpiresAt = Now.AddHours(8),
            ClientLabel = "Step7E2e"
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
            builder.UseSetting("BuildZync:Session:Issuer", "https://step7.buildzync.test");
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
