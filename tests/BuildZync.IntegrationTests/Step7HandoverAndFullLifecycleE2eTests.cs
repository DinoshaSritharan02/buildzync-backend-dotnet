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

    [Fact]
    public async Task Task_acceptance_drives_100pct_milestone_progression_handover_documents_and_owner_review()
    {
        var dbName = "step7_progress_handover_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName);
        await SeedActorsAsync(factory.Services);

        using (var seedScope = factory.Services.CreateScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            db.Projects.Add(new Project
            {
                Id = "prj_s7_e2e",
                ProjectCode = "BZ-S7-PROG",
                OwnerUserId = "usr_s7_owner",
                AwardedContractorOrgId = "org_s7",
                Title = "Lotus Villa Progress & Handover",
                Location = "Colombo",
                District = "Colombo",
                ProjectType = "Residential",
                Status = "ACTIVE",
                ApprovedContractMinorUnits = 200_000_000L,
                BaselineBudgetMinorUnits = 200_000_000L,
                CreatedAt = Now,
                UpdatedAt = Now,
                RowVersion = 1L
            });
            db.Set<StaffAssignment>().Add(new StaffAssignment
            {
                Id = "sa_s7_e2e_sup",
                ProjectId = "prj_s7_e2e",
                UserId = "usr_s7_sup",
                OrgId = "org_s7",
                AssignedRole = AccountCategories.SiteSupervisor,
                AssignedByUserId = "usr_s7_pm",
                IsActive = true,
                AssignedAt = Now
            });
            db.Set<WorkPackage>().Add(new WorkPackage
            {
                Id = "wp_s7_e2e",
                ProjectId = "prj_s7_e2e",
                Code = "WP-S7",
                Title = "Full Villa Works",
                DisplayOrder = 1,
                CreatedAt = Now
            });
            db.Set<Milestone>().AddRange(
                new Milestone
                {
                    Id = "ms_s7_1",
                    ProjectId = "prj_s7_e2e",
                    WorkPackageId = "wp_s7_e2e",
                    Title = "Roof Full Work",
                    SequenceOrder = 1,
                    WeightPercentage = 50,
                    TargetDate = new DateOnly(2026, 12, 3),
                    Status = "Pending",
                    PlannedAmountMinorUnits = 100_000_000L,
                    CreatedAt = Now
                },
                new Milestone
                {
                    Id = "ms_s7_2",
                    ProjectId = "prj_s7_e2e",
                    WorkPackageId = "wp_s7_e2e",
                    Title = "Mid Work Finishes",
                    SequenceOrder = 2,
                    WeightPercentage = 50,
                    TargetDate = new DateOnly(2026, 12, 26),
                    Status = "Pending",
                    PlannedAmountMinorUnits = 100_000_000L,
                    CreatedAt = Now
                });
            db.Set<ProjectTask>().AddRange(
                new ProjectTask
                {
                    Id = "tsk_s7_1a",
                    ProjectId = "prj_s7_e2e",
                    MilestoneId = "ms_s7_1",
                    WorkPackageId = "wp_s7_e2e",
                    TaskCode = "T-101",
                    Title = "Column Rebur",
                    Status = "Pending",
                    CompletionPct = 0,
                    AssignedToUserId = "usr_s7_sup",
                    CreatedAt = Now,
                    UpdatedAt = Now
                },
                new ProjectTask
                {
                    Id = "tsk_s7_1b",
                    ProjectId = "prj_s7_e2e",
                    MilestoneId = "ms_s7_1",
                    WorkPackageId = "wp_s7_e2e",
                    TaskCode = "T-102",
                    Title = "Roof Deck Concrete",
                    Status = "Pending",
                    CompletionPct = 0,
                    AssignedToUserId = "usr_s7_sup",
                    CreatedAt = Now,
                    UpdatedAt = Now
                },
                new ProjectTask
                {
                    Id = "tsk_s7_2a",
                    ProjectId = "prj_s7_e2e",
                    MilestoneId = "ms_s7_2",
                    WorkPackageId = "wp_s7_e2e",
                    TaskCode = "T-201",
                    Title = "External Plastering",
                    Status = "Pending",
                    CompletionPct = 0,
                    AssignedToUserId = "usr_s7_sup",
                    CreatedAt = Now,
                    UpdatedAt = Now
                });
            await db.SaveChangesAsync();
        }

        var pmToken = await IssueSessionAsync(factory.Services, "usr_s7_pm", AccountCategories.ContractorPm);
        var supToken = await IssueSessionAsync(factory.Services, "usr_s7_sup", AccountCategories.SiteSupervisor);
        var ownerToken = await IssueSessionAsync(factory.Services, "usr_s7_owner", AccountCategories.ProjectOwner);
        using var client = factory.CreateClient();

        // 1. Initially all milestones (including Pending) and ALL tasks appear with real statuses; Handover publish is blocked!
        var snap0 = await (await SendAsync(client, HttpMethod.Get, "/v1/owner/projects/prj_s7_e2e/workspace", ownerToken))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(snap0.GetProperty("project").GetProperty("allMilestonesAccepted").GetBoolean());
        var ms0List = snap0.GetProperty("milestones").EnumerateArray().ToList();
        Assert.Equal(2, ms0List.Count);
        Assert.Equal("Pending", ms0List[0].GetProperty("status").GetString());
        Assert.Equal(2, ms0List[0].GetProperty("wbsTasks").GetArrayLength());
        Assert.All(ms0List[0].GetProperty("wbsTasks").EnumerateArray(), t => Assert.Equal("Pending", t.GetProperty("status").GetString()));
        Assert.Null(ms0List[0].GetProperty("aiCheck").ValueKind == JsonValueKind.Null ? null : "non-null");

        var blockedHnd = await SendJsonAsync(client, HttpMethod.Post, "/v1/contractor/projects/prj_s7_e2e/handover/package", pmToken, new
        {
            action = "publish",
            notes = "{}"
        });
        Assert.Equal(HttpStatusCode.Conflict, blockedHnd.StatusCode);

        // 2. Supervisor completes tsk_s7_1a -> becomes PendingPMVerification in wbsTasks; PM publishes -> Owner accepts -> Roof Full Work = 50%
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Post, "/v1/supervisor/projects/prj_s7_e2e/tasks/tsk_s7_1a/submit-completion", supToken, new
        {
            photos = new[] { "/v1/files/r1a.jpg" },
            completionNotes = "Rebar done"
        })).StatusCode);

        var snapPmReview = await (await SendAsync(client, HttpMethod.Get, "/v1/owner/projects/prj_s7_e2e/workspace", ownerToken))
            .Content.ReadFromJsonAsync<JsonElement>();
        var t1aBeforePublish = snapPmReview.GetProperty("milestones")[0].GetProperty("wbsTasks").EnumerateArray().Single(x => x.GetProperty("id").GetString() == "tsk_s7_1a");
        Assert.Equal("PendingPMVerification", t1aBeforePublish.GetProperty("status").GetString());

        Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, HttpMethod.Post, "/v1/contractor/projects/prj_s7_e2e/wbs/tasks/tsk_s7_1a/publish", pmToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, HttpMethod.Post, "/v1/owner/projects/prj_s7_e2e/tasks/tsk_s7_1a/accept", ownerToken)).StatusCode);

        var snapHalf = await (await SendAsync(client, HttpMethod.Get, "/v1/owner/projects/prj_s7_e2e/workspace", ownerToken))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(50.0, snapHalf.GetProperty("milestones")[0].GetProperty("acceptedProgress").GetDouble());
        Assert.Equal(1, snapHalf.GetProperty("milestones")[0].GetProperty("acceptedTasksCount").GetInt32());
        Assert.Equal(2, snapHalf.GetProperty("milestones")[0].GetProperty("totalTasksCount").GetInt32());

        // 3. Complete & Accept remaining tasks in BOTH milestones -> each reaches 100% Accepted and Handover unlocks
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Post, "/v1/supervisor/projects/prj_s7_e2e/tasks/tsk_s7_1b/submit-completion", supToken, new { photos = new[] { "/v1/files/r1b.jpg" }, completionNotes = "Slab poured" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, HttpMethod.Post, "/v1/contractor/projects/prj_s7_e2e/wbs/tasks/tsk_s7_1b/publish", pmToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, HttpMethod.Post, "/v1/owner/projects/prj_s7_e2e/tasks/tsk_s7_1b/accept", ownerToken)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Post, "/v1/supervisor/projects/prj_s7_e2e/tasks/tsk_s7_2a/submit-completion", supToken, new { photos = new[] { "/v1/files/r2a.jpg" }, completionNotes = "Plastering done" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, HttpMethod.Post, "/v1/contractor/projects/prj_s7_e2e/wbs/tasks/tsk_s7_2a/publish", pmToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, HttpMethod.Post, "/v1/owner/projects/prj_s7_e2e/tasks/tsk_s7_2a/accept", ownerToken)).StatusCode);

        var snapDone = await (await SendAsync(client, HttpMethod.Get, "/v1/owner/projects/prj_s7_e2e/workspace", ownerToken))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(snapDone.GetProperty("project").GetProperty("allMilestonesAccepted").GetBoolean());
        Assert.Equal("Accepted", snapDone.GetProperty("milestones")[0].GetProperty("status").GetString());
        Assert.Equal(100.0, snapDone.GetProperty("milestones")[0].GetProperty("acceptedProgress").GetDouble());
        Assert.Equal("Accepted", snapDone.GetProperty("milestones")[1].GetProperty("status").GetString());
        Assert.Equal(100.0, snapDone.GetProperty("milestones")[1].GetProperty("acceptedProgress").GetDouble());

        // 4. Contractor PM publishes Handover with real uploaded Warranties, As-Builts & Completion Cert Documents -> Owner sees docs, acknowledges, and submits rating/review
        var pkgSnapshotJson = JsonSerializer.Serialize(new
        {
            warranties = new[]
            {
                new { id = "war_1", title = "Sika 10-Year Roof Warranty", provider = "Sika Lanka", durationYears = 10, issueDate = "2026-12-10", expiryDate = "2036-12-10", fileName = "Sika-Warranty.pdf", documentUrl = "/v1/files/ast_w1/download-url" }
            },
            asBuiltDrawings = new[]
            {
                new { id = "asb_1", drawingNumber = "ARC-ASB-01", title = "Final As-Built Villa Layout", discipline = "Architectural", revision = "Rev C", publishedDate = "2026-12-10", fileName = "ARC-ASB-01.pdf", documentUrl = "/v1/files/ast_d1/download-url" }
            },
            documents = new[]
            {
                new { id = "hdoc_1", title = "Municipal Completion & COC Pack", category = "CompletionCertificate", fileName = "COC-Signed.pdf", documentUrl = "/v1/files/ast_c1/download-url", uploadedAt = "2026-12-10", notes = "Signed closeout" }
            }
        });

        var pubHndRes = await SendJsonAsync(client, HttpMethod.Post, "/v1/contractor/projects/prj_s7_e2e/handover/package", pmToken, new
        {
            action = "publish",
            notes = pkgSnapshotJson
        });
        Assert.Equal(HttpStatusCode.OK, pubHndRes.StatusCode);

        var ownerHnd = await (await SendAsync(client, HttpMethod.Get, "/v1/owner/projects/prj_s7_e2e/handover", ownerToken))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Sika 10-Year Roof Warranty", ownerHnd.GetProperty("warrantyDocuments")[0].GetProperty("title").GetString());
        Assert.Equal("Final As-Built Villa Layout", ownerHnd.GetProperty("asBuiltDrawings")[0].GetProperty("title").GetString());
        Assert.Equal("Municipal Completion & COC Pack", ownerHnd.GetProperty("operationManuals")[0].GetProperty("title").GetString());

        Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, HttpMethod.Post, "/v1/owner/projects/prj_s7_e2e/handover/acknowledge", ownerToken)).StatusCode);

        var revRes = await SendJsonAsync(client, HttpMethod.Post, "/v1/owner/projects/prj_s7_e2e/reviews", ownerToken, new
        {
            overallRating = 5,
            punctualityRating = 5,
            qualityRating = 5,
            budgetRating = 5,
            comment = "All milestones and handover warranty documents delivered cleanly."
        });
        Assert.Equal(HttpStatusCode.OK, revRes.StatusCode);
        var revJson = await revRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(5.0, revJson.GetProperty("ownerRating").GetDouble());
        Assert.Equal("All milestones and handover warranty documents delivered cleanly.", revJson.GetProperty("ownerReviewComment").GetString());
    }

    [Fact]
    public async Task Contractor_created_project_links_owner_by_invite_or_code_and_runs_identical_execution_flow()
    {
        var dbName = "ctr_proj_link_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName);
        await SeedActorsAsync(factory.Services);

        var ownerToken = await IssueSessionAsync(factory.Services, "usr_s7_owner", AccountCategories.ProjectOwner);
        var pmToken = await IssueSessionAsync(factory.Services, "usr_s7_pm", AccountCategories.ContractorPm);
        var supToken = await IssueSessionAsync(factory.Services, "usr_s7_sup", AccountCategories.SiteSupervisor);
        using var client = factory.CreateClient();

        // 1. Contractor PM creates project with email invite -> Owner sees it in pending invites & accepts
        using var createRes = await SendJsonAsync(client, HttpMethod.Post, "/v1/contractor/projects", pmToken, new
        {
            title = "Kandy Hillside Residence",
            projectType = "Residential",
            location = "Peradeniya Road, Kandy",
            district = "Kandy",
            startDate = "2026-12-10",
            expectedCompletionDate = "2027-08-10",
            approvedContractMinorUnits = 15_000_000_00L,
            retentionPct = 7.5m,
            defectLiabilityMonths = 12,
            ownerEmail = "own7@test.lk",
            ownerName = "Owner Seven",
            milestones = new[]
            {
                new { title = "Substructure & Footings", plannedAmountMinorUnits = 6_000_000_00L, targetDate = "2027-02-15" },
                new { title = "Superstructure & Roof", plannedAmountMinorUnits = 9_000_000_00L, targetDate = "2027-08-01" }
            }
        });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        var createdJson = await createRes.Content.ReadFromJsonAsync<JsonElement>();
        var projectId = createdJson.GetProperty("id").GetString()!;
        Assert.Equal("ContractorOriginated", createdJson.GetProperty("originType").GetString());
        Assert.Equal("PendingOwnerLink", createdJson.GetProperty("privateOwnerLinkStatus").GetString());
        var inviteCode = createdJson.GetProperty("inviteCode").GetString()!;
        Assert.StartsWith("BZ-", inviteCode);

        // Before Owner accepts, Owner does NOT yet see it in active projects, only in project-invites
        using var preAcceptProjectsRes = await SendAsync(client, HttpMethod.Get, "/v1/owner/projects", ownerToken);
        var preAcceptList = await preAcceptProjectsRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Empty(preAcceptList.GetProperty("items").EnumerateArray());

        using var invitesRes = await SendAsync(client, HttpMethod.Get, "/v1/owner/project-invites", ownerToken);
        Assert.Equal(HttpStatusCode.OK, invitesRes.StatusCode);
        var invitesJson = await invitesRes.Content.ReadFromJsonAsync<JsonElement>();
        var inviteItem = Assert.Single(invitesJson.GetProperty("items").EnumerateArray());
        var inviteId = inviteItem.GetProperty("id").GetString()!;
        Assert.Equal(projectId, inviteItem.GetProperty("projectId").GetString());
        Assert.Equal(7.5m, inviteItem.GetProperty("retentionPct").GetDecimal());
        Assert.Equal(2, inviteItem.GetProperty("milestonesCount").GetInt32());

        using var acceptRes = await SendJsonAsync(client, HttpMethod.Post, $"/v1/owner/project-invites/{inviteId}/accept", ownerToken, new { });
        Assert.Equal(HttpStatusCode.OK, acceptRes.StatusCode);
        var acceptJson = await acceptRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Linked", acceptJson.GetProperty("status").GetString());
        Assert.False(string.IsNullOrWhiteSpace(acceptJson.GetProperty("agreementId").GetString()));

        // Verify Owner workspace has identical contract, retention, DLP, and milestones
        using var wsRes = await SendAsync(client, HttpMethod.Get, $"/v1/owner/projects/{projectId}/workspace", ownerToken);
        Assert.Equal(HttpStatusCode.OK, wsRes.StatusCode);
        var wsJson = await wsRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(15_000_000_00L, wsJson.GetProperty("project").GetProperty("contractAmountMinorUnits").GetInt64());
        Assert.Equal(7.5m, wsJson.GetProperty("project").GetProperty("retentionPct").GetDecimal());
        Assert.Equal(12, wsJson.GetProperty("project").GetProperty("defectLiabilityMonths").GetInt32());
        var msArray = wsJson.GetProperty("milestones").EnumerateArray().ToArray();
        Assert.Equal(2, msArray.Length);
        var ms1Id = msArray[0].GetProperty("id").GetString()!;

        // 2. Second project created WITHOUT ownerEmail -> Owner claims via Join Code (BZ-XXXXXX)
        using var codeCreateRes = await SendJsonAsync(client, HttpMethod.Post, "/v1/contractor/projects", pmToken, new
        {
            title = "Galle Fort Courtyard Villa",
            projectType = "Residential",
            location = "Lighthouse Street, Galle",
            district = "Galle",
            approvedContractMinorUnits = 8_000_000_00L,
            retentionPct = 5.0m,
            defectLiabilityMonths = 6,
            milestones = new[]
            {
                new { title = "Phase 1 Restoration", plannedAmountMinorUnits = 8_000_000_00L, targetDate = "2027-06-01" }
            }
        });
        Assert.Equal(HttpStatusCode.Created, codeCreateRes.StatusCode);
        var codeProj = await codeCreateRes.Content.ReadFromJsonAsync<JsonElement>();
        var codeProjectId = codeProj.GetProperty("id").GetString()!;
        var joinCode = codeProj.GetProperty("inviteCode").GetString()!;

        using var claimCodeRes = await SendJsonAsync(client, HttpMethod.Post, "/v1/owner/project-invites/claim", ownerToken, new { inviteCode = joinCode });
        Assert.Equal(HttpStatusCode.OK, claimCodeRes.StatusCode);
        var claimJson = await claimCodeRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(codeProjectId, claimJson.GetProperty("projectId").GetString());

        // 3. Execution parity check on project 1: PM creates task -> Supervisor completes -> PM publishes -> Owner accepts
        using var taskRes = await SendJsonAsync(client, HttpMethod.Post, $"/v1/contractor/projects/{projectId}/tasks", pmToken, new
        {
            milestoneId = ms1Id,
            title = "Pour Raft Foundation Slab",
            assignedSupervisorId = "usr_s7_sup",
            priority = "High"
        });
        Assert.Equal(HttpStatusCode.Created, taskRes.StatusCode);
        var taskId = (await taskRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;

        using var supDone = await SendJsonAsync(client, HttpMethod.Post, $"/v1/supervisor/projects/{projectId}/tasks/{taskId}/submit-completion", supToken, new
        {
            completionNotes = "Raft slab poured.",
            photos = new[] { "https://files.buildzync.test/raft.jpg" }
        });
        Assert.Equal(HttpStatusCode.OK, supDone.StatusCode);

        using var pmPub = await SendJsonAsync(client, HttpMethod.Post, $"/v1/contractor/projects/{projectId}/wbs/tasks/{taskId}/publish", pmToken, new { });
        Assert.Equal(HttpStatusCode.OK, pmPub.StatusCode);

        using var ownerAcc = await SendJsonAsync(client, HttpMethod.Post, $"/v1/owner/projects/{projectId}/tasks/{taskId}/accept", ownerToken, new { });
        Assert.Equal(HttpStatusCode.OK, ownerAcc.StatusCode);

        using var wsAfter = await SendAsync(client, HttpMethod.Get, $"/v1/owner/projects/{projectId}/workspace", ownerToken);
        var wsAfterJson = await wsAfter.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, wsAfterJson.GetProperty("project").GetProperty("completedMilestonesCount").GetInt32());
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
