using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Procurement;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Shared;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Workforce;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BuildZync.IntegrationTests;

public sealed class Step4FinancialClaimsAndVariationsTests
{
    private const string ModelOnlyConnection =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public void RetentionPolicyCalculator_enforces_5pct_holdback_and_zero_holdback_on_release_claims()
    {
        var std = RetentionPolicyCalculator.ComputeClaimBreakdown("MilestoneProgress", 10_000_000L, 5.00m);
        Assert.Equal(10_000_000L, std.GrossAmountMinorUnits);
        Assert.Equal(500_000L, std.RetentionHoldbackMinorUnits);
        Assert.Equal(9_500_000L, std.NetPayableMinorUnits);

        var release = RetentionPolicyCalculator.ComputeClaimBreakdown("RetentionRelease", 500_000L, 5.00m);
        Assert.Equal(0L, release.RetentionHoldbackMinorUnits);
        Assert.Equal(500_000L, release.NetPayableMinorUnits);

        var acceptedAt = new DateTimeOffset(2027, 1, 15, 0, 0, 0, TimeSpan.Zero);
        var summary = RetentionPolicyCalculator.SummarizeProject(5.00m, 12,
        [
            new MilestoneClaim { Id = "c1", ProjectId = "p1", ClaimNumber = "C1", ClaimType = "MilestoneProgress", TotalClaimedMinorUnits = 10_000_000L, Status = "Approved", CreatedAt = Now },
            new MilestoneClaim { Id = "c2", ProjectId = "p1", ClaimNumber = "C2", ClaimType = "MilestoneProgress", TotalClaimedMinorUnits = 2_000_000L, Status = "Draft", CreatedAt = Now }
        ], acceptedAt);
        Assert.Equal(500_000L, summary.TotalRetentionHeldMinorUnits);
        Assert.Equal(500_000L, summary.RetentionOutstandingMinorUnits);
        Assert.Equal(acceptedAt.AddMonths(12), summary.DlpReleaseEligibleAt);
    }

    [Fact]
    public async Task Claims_retention_payment_guards_variations_and_finish_upgrade_VO_work_end_to_end()
    {
        var dbName = "step4_fin_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName);
        await SeedFinancialScenarioAsync(factory.Services);

        var pmToken = await IssueSessionAsync(factory.Services, "usr_s4_pm", AccountCategories.ContractorPm);
        var ownerToken = await IssueSessionAsync(factory.Services, "usr_s4_owner", AccountCategories.ProjectOwner);

        using var client = factory.CreateClient();

        // 1. Draft claim preserves Draft status and nullable SubmittedAt without failing ExtraCost validation when clean
        var draftClaimResp = await SendJsonAsync(client, HttpMethod.Post, "/v1/contractor/projects/prj_s4/claims", pmToken, new
        {
            title = "Draft Slab Valuation",
            claimCategory = "MilestoneProgress",
            plannedBaseCostLkr = 100_000L,
            isDraft = true
        });
        Assert.Equal(HttpStatusCode.Created, draftClaimResp.StatusCode);
        var draftJson = await draftClaimResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Draft", draftJson.GetProperty("status").GetString());
        Assert.Equal(95_000m, draftJson.GetProperty("netPayableLkr").GetDecimal());

        // 2. Claim with unforeseen extra without reason -> 400 BadRequest
        var missingReasonResp = await SendJsonAsync(client, HttpMethod.Post, "/v1/contractor/projects/prj_s4/claims", pmToken, new
        {
            title = "Extra Claim",
            plannedBaseCostLkr = 10_000L,
            unforeseenExtraCostLkr = 5_000L
        });
        Assert.Equal(HttpStatusCode.BadRequest, missingReasonResp.StatusCode);

        // 3. Submit claim 1, Owner approves, Owner overpayment > NetPayable (95% of 100,000 = 95,000) -> 400
        var subClaimResp = await SendJsonAsync(client, HttpMethod.Post, "/v1/contractor/projects/prj_s4/claims", pmToken, new
        {
            title = "Substructure Interim Claim",
            claimCategory = "MilestoneProgress",
            plannedBaseCostLkr = 100_000L
        });
        Assert.Equal(HttpStatusCode.Created, subClaimResp.StatusCode);
        var claimId = (await subClaimResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;

        // Paying before Owner approves -> 409 Conflict
        var payUnapproved = await SendJsonAsync(client, HttpMethod.Post, "/v1/owner/projects/prj_s4/payments", ownerToken, new
        {
            claimId, paymentRef = "SLIP-01", paymentMethod = "BankTransfer", bankName = "BOC", amountPaidMinorUnits = 9_500_000L
        });
        Assert.Equal(HttpStatusCode.Conflict, payUnapproved.StatusCode);

        var approveResp = await SendJsonAsync(client, HttpMethod.Post, $"/v1/owner/projects/prj_s4/claims/{claimId}/approve", ownerToken, new { });
        Assert.Equal(HttpStatusCode.OK, approveResp.StatusCode);

        var overpayResp = await SendJsonAsync(client, HttpMethod.Post, "/v1/owner/projects/prj_s4/payments", ownerToken, new
        {
            claimId, paymentRef = "SLIP-OVER", paymentMethod = "BankTransfer", bankName = "BOC", amountPaidMinorUnits = 9_600_000L
        });
        Assert.Equal(HttpStatusCode.BadRequest, overpayResp.StatusCode);

        // Pay exact Net Payable (95,000 LKR = 9,500,000 minor units)
        var payOk = await SendJsonAsync(client, HttpMethod.Post, "/v1/owner/projects/prj_s4/payments", ownerToken, new
        {
            claimId, paymentRef = "SLIP-EXACT-95", paymentMethod = "BankTransfer", bankName = "BOC", amountPaidMinorUnits = 9_500_000L
        });
        Assert.Equal(HttpStatusCode.Created, payOk.StatusCode);
        var payId = (await payOk.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;

        // Duplicate payment ref blocked cleanly with 409 Conflict
        var dupPay = await SendJsonAsync(client, HttpMethod.Post, "/v1/owner/projects/prj_s4/payments", ownerToken, new
        {
            claimId, paymentRef = "SLIP-EXACT-95", paymentMethod = "BankTransfer", bankName = "BOC", amountPaidMinorUnits = 100_00L
        });
        Assert.Equal(HttpStatusCode.Conflict, dupPay.StatusCode);

        // PM verifies payment -> Claim becomes PaidAcknowledged (net payable settled with 5% retention retained)
        var verifyResp = await SendJsonAsync(client, HttpMethod.Post, $"/v1/contractor/payments/{payId}/verify", pmToken, new { actualAmountLkr = 95_000L });
        Assert.Equal(HttpStatusCode.OK, verifyResp.StatusCode);

        var finCheck = await SendAsync(client, HttpMethod.Get, "/v1/contractor/projects/prj_s4/finance", pmToken);
        var finJson = await finCheck.Content.ReadFromJsonAsync<JsonElement>();
        var verifiedClaim = finJson.GetProperty("claims").EnumerateArray().First(c => c.GetProperty("id").GetString() == claimId);
        Assert.Equal("PaidAcknowledged", verifiedClaim.GetProperty("status").GetString());
        Assert.Equal(0m, verifiedClaim.GetProperty("outstandingBalanceLkr").GetDecimal());
        Assert.Equal(5_000m, verifiedClaim.GetProperty("retentionHoldbackLkr").GetDecimal());

        // 4. Retention release claim blocked before Handover accepted -> 409
        var earlyRet = await SendJsonAsync(client, HttpMethod.Post, "/v1/contractor/projects/prj_s4/claims", pmToken, new
        {
            title = "Early Retention", claimCategory = "RetentionRelease", plannedBaseCostLkr = 5_000L
        });
        Assert.Equal(HttpStatusCode.Conflict, earlyRet.StatusCode);

        // 5. Variation auto-apply on Owner approval + idempotent baseline ack + finish upgrade VO
        var voCreate = await SendJsonAsync(client, HttpMethod.Post, "/v1/contractor/projects/prj_s4/variations", pmToken, new
        {
            title = "Deepened Strip Footings", costImpactLkr = 200_000L, scheduleDays = 5, justification = "Soil test"
        });
        Assert.Equal(HttpStatusCode.Created, voCreate.StatusCode);
        var voId = (await voCreate.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;

        var decideResp = await SendJsonAsync(client, HttpMethod.Post, $"/v1/owner/projects/prj_s4/variations/{voId}/decide", ownerToken, new { approved = true, reason = "Proceed" });
        Assert.Equal(HttpStatusCode.OK, decideResp.StatusCode);

        // First pm-apply-baseline succeeds cleanly without double-adding, second returns 409
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Post, $"/v1/contractor/projects/prj_s4/variations/{voId}/pm-apply-baseline", pmToken, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await SendJsonAsync(client, HttpMethod.Post, $"/v1/contractor/projects/prj_s4/variations/{voId}/pm-apply-baseline", pmToken, new { })).StatusCode);

        // Selecting paid Finish option creates linked VO & adds delta once
        var decResp = await SendJsonAsync(client, HttpMethod.Post, "/v1/owner/projects/prj_s4/decisions/dec_s4/select", ownerToken, new
        {
            selectedOptionId = "opt_s4_upg", choiceNote = "Italian Porcelain"
        });
        Assert.Equal(HttpStatusCode.OK, decResp.StatusCode);
        var decJson = await decResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(string.IsNullOrWhiteSpace(decJson.GetProperty("linkedVariationId").GetString()));

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
        var finalProj = await db.Projects.AsNoTracking().SingleAsync(p => p.Id == "prj_s4");
        // Base 5,000,000 + VO 200,000 + Finish upgrade 150,000 = 5,350,000 LKR (535,000,000 minor units)
        Assert.Equal(535_000_000L, finalProj.ApprovedContractMinorUnits);
        Assert.Equal(new DateOnly(2027, 6, 6), finalProj.ExpectedCompletionDate);
    }

    [Fact]
    public async Task OptionB_attendance_stage_lock_overtime_and_crew_payroll_settlement_work_end_to_end()
    {
        var dbName = "step4_payroll_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName);
        await SeedFinancialScenarioAsync(factory.Services);

        using (var seedScope = factory.Services.CreateScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            db.Users.Add(new User
            {
                Id = "usr_s4_sup",
                FullName = "Sup Four",
                Email = "sup4@test.lk",
                Phone = "+94772000003",
                PasswordHash = "x",
                AccountCategory = AccountCategories.SiteSupervisor,
                AccountState = AccountStates.Active,
                OrganisationId = "org_s4",
                RegisteredAt = Now,
                TokenVersion = 1
            });
            db.Set<StaffAssignment>().Add(new StaffAssignment
            {
                Id = "sa_s4_sup",
                OrgId = "org_s4",
                ProjectId = "prj_s4",
                UserId = "usr_s4_sup",
                AssignedRole = "SiteSupervisor",
                AssignedByUserId = "usr_s4_pm",
                IsActive = true,
                AssignedAt = Now
            });
            db.Set<WorkPackage>().Add(new WorkPackage
            {
                Id = "wp_s4",
                ProjectId = "prj_s4",
                Code = "WP-S4",
                Title = "Main Works",
                DisplayOrder = 1,
                CreatedAt = Now
            });
            db.Set<Milestone>().AddRange(
                new Milestone
                {
                    Id = "ms_s4_1",
                    ProjectId = "prj_s4",
                    WorkPackageId = "wp_s4",
                    Title = "Foundation",
                    SequenceOrder = 1,
                    WeightPercentage = 40,
                    TargetDate = new DateOnly(2027, 2, 1),
                    Status = "Completed",
                    PlannedAmountMinorUnits = 200_000_000L,
                    TotalClaimableAmountMinorUnits = 200_000_000L,
                    CreatedAt = Now
                },
                new Milestone
                {
                    Id = "ms_s4_2",
                    ProjectId = "prj_s4",
                    WorkPackageId = "wp_s4",
                    Title = "Ground Floor Slabs",
                    SequenceOrder = 2,
                    WeightPercentage = 60,
                    TargetDate = new DateOnly(2027, 4, 1),
                    Status = "InProgress",
                    PlannedAmountMinorUnits = 300_000_000L,
                    TotalClaimableAmountMinorUnits = 300_000_000L,
                    CreatedAt = Now
                });
            db.Set<ProjectTask>().Add(new ProjectTask
            {
                Id = "tsk_s4_2",
                ProjectId = "prj_s4",
                MilestoneId = "ms_s4_2",
                WorkPackageId = "wp_s4",
                TaskCode = "WBS-201",
                Title = "Slab Formwork & Rebar",
                Status = "InProgress",
                CompletionPct = 35,
                AssignedToUserId = "usr_s4_sup",
                CreatedAt = Now,
                UpdatedAt = Now
            });
            await db.SaveChangesAsync();
        }

        var pmToken = await IssueSessionAsync(factory.Services, "usr_s4_pm", AccountCategories.ContractorPm);
        var supToken = await IssueSessionAsync(factory.Services, "usr_s4_sup", AccountCategories.SiteSupervisor);
        using var client = factory.CreateClient();

        // 1. PM registers a worker with 4,000 LKR daily rate -> hourly = 500, OT 1.5x = 750/hr
        var workerResp = await SendJsonAsync(client, HttpMethod.Post, "/v1/supervisor/projects/prj_s4/workers", pmToken, new
        {
            fullName = "Nimal Perera",
            trade = "Mason",
            dailyRateLkr = 4000L
        });
        Assert.Equal(HttpStatusCode.Created, workerResp.StatusCode);
        var workerId = (await workerResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;

        // 2. Supervisor marks Present + 2h OT against taskId tsk_s4_2 (auto-resolves ms_s4_2)
        const string workDate = "2026-12-01";
        var attResp = await SendJsonAsync(client, HttpMethod.Post, "/v1/supervisor/projects/prj_s4/attendance", supToken, new
        {
            workerId,
            date = workDate,
            status = "Present",
            taskId = "tsk_s4_2",
            overtimeHours = 2m
        });
        Assert.Equal(HttpStatusCode.Created, attResp.StatusCode);
        var attJson = await attResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ms_s4_2", attJson.GetProperty("milestoneId").GetString());
        Assert.Equal(2d, attJson.GetProperty("overtimeHours").GetDouble());
        var shiftId = attJson.GetProperty("id").GetString()!;

        // 3. Before muster is verified: finance returns shift with isMusterVerified=false, payroll settle blocked 409
        var finPre = await (await SendAsync(client, HttpMethod.Get, "/v1/contractor/projects/prj_s4/finance", pmToken))
            .Content.ReadFromJsonAsync<JsonElement>();
        var preShift = finPre.GetProperty("salaryPoolShifts").EnumerateArray().Single(s => s.GetProperty("id").GetString() == shiftId);
        Assert.Equal("ms_s4_2", preShift.GetProperty("milestoneId").GetString());
        Assert.False(preShift.GetProperty("isMusterVerified").GetBoolean());
        Assert.Equal(5500m, preShift.GetProperty("calculatedWageLkr").GetDecimal()); // 4000 + (500 * 1.5 * 2 = 1500)

        var unverifiedSettle = await SendJsonAsync(client, HttpMethod.Post, "/v1/contractor/projects/prj_s4/payroll/settle", pmToken, new
        {
            shiftIds = new[] { shiftId },
            paymentMode = "Cash"
        });
        Assert.Equal(HttpStatusCode.Conflict, unverifiedSettle.StatusCode);

        // 4. Supervisor uploads muster -> PM verifies & locks -> Attendance edit now rejected with 409 Conflict
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Post, "/v1/supervisor/projects/prj_s4/attendance/muster-photo", supToken, new
        {
            date = workDate,
            photoUrl = "https://cdn.buildzync.test/muster-optb.jpg"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, HttpMethod.Post, "/v1/supervisor/projects/prj_s4/attendance/muster-photo/verify", pmToken, new
        {
            date = workDate,
            approve = true,
            pmNotes = "Headcount verified"
        })).StatusCode);

        var lockedEdit = await SendJsonAsync(client, HttpMethod.Post, "/v1/supervisor/projects/prj_s4/attendance", supToken, new
        {
            workerId,
            date = workDate,
            status = "HalfDay",
            auditNote = "Late edit attempt"
        });
        Assert.Equal(HttpStatusCode.Conflict, lockedEdit.StatusCode);

        // 5. Settle payroll succeeds -> creates Labor ContractorExpense under ms_s4_2 and clears shift from pool
        var settleOk = await SendJsonAsync(client, HttpMethod.Post, "/v1/contractor/projects/prj_s4/payroll/settle", pmToken, new
        {
            shiftIds = new[] { shiftId },
            paymentMode = "BankTransfer"
        });
        Assert.Equal(HttpStatusCode.OK, settleOk.StatusCode);
        var settleJson = await settleOk.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(5500m, settleJson.GetProperty("totalPaidLkr").GetDecimal());
        var createdExp = settleJson.GetProperty("expensesCreated").EnumerateArray().Single();
        Assert.Equal("Labor", createdExp.GetProperty("category").GetString());
        Assert.Equal("ms_s4_2", createdExp.GetProperty("milestoneId").GetString());
        Assert.Equal(5500m, createdExp.GetProperty("amountLkr").GetDecimal());

        // 6. Double-settle blocked with 409 Conflict; GET finance no longer lists settled shift
        var doubleSettle = await SendJsonAsync(client, HttpMethod.Post, "/v1/contractor/projects/prj_s4/payroll/settle", pmToken, new
        {
            shiftIds = new[] { shiftId },
            paymentMode = "Cash"
        });
        Assert.Equal(HttpStatusCode.Conflict, doubleSettle.StatusCode);

        var finPost = await (await SendAsync(client, HttpMethod.Get, "/v1/contractor/projects/prj_s4/finance", pmToken))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, finPost.GetProperty("salaryPoolShifts").GetArrayLength());
        var laborExp = finPost.GetProperty("expenses").EnumerateArray().Single(e => e.GetProperty("category").GetString() == "Labor");
        Assert.Equal("ms_s4_2", laborExp.GetProperty("milestoneId").GetString());
        Assert.Equal(5500m, laborExp.GetProperty("amountLkr").GetDecimal());
    }

    [Fact]
    public async Task Pm_and_owner_rejections_propagate_directly_to_supervisor_material_requisitions()
    {
        var dbName = "step4_proc_reject_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName);
        await SeedFinancialScenarioAsync(factory.Services);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            db.Users.Add(new User
            {
                Id = "usr_s4_sup_rej",
                FullName = "Sup Rej",
                Email = "suprej@test.lk",
                Phone = "+94772000099",
                PasswordHash = "x",
                AccountCategory = AccountCategories.SiteSupervisor,
                AccountState = AccountStates.Active,
                OrganisationId = "org_s4",
                RegisteredAt = Now,
                TokenVersion = 1
            });
            db.Set<StaffAssignment>().Add(new StaffAssignment
            {
                Id = "sa_s4_sup_rej",
                OrgId = "org_s4",
                ProjectId = "prj_s4",
                UserId = "usr_s4_sup_rej",
                AssignedRole = "SiteSupervisor",
                AssignedByUserId = "usr_s4_pm",
                IsActive = true,
                AssignedAt = Now
            });
            db.Set<WorkPackage>().Add(new WorkPackage
            {
                Id = "wp_s4_rej",
                ProjectId = "prj_s4",
                Code = "WP-REJ",
                Title = "Procurement Works",
                DisplayOrder = 1,
                CreatedAt = Now
            });
            db.Set<Milestone>().Add(new Milestone
            {
                Id = "ms_s4_rej",
                ProjectId = "prj_s4",
                WorkPackageId = "wp_s4_rej",
                Title = "Structure",
                SequenceOrder = 1,
                WeightPercentage = 100,
                TargetDate = new DateOnly(2027, 4, 1),
                Status = "InProgress",
                PlannedAmountMinorUnits = 500_000_000L,
                TotalClaimableAmountMinorUnits = 500_000_000L,
                CreatedAt = Now
            });
            db.Set<ProjectTask>().Add(new ProjectTask
            {
                Id = "tsk_s4_rej",
                ProjectId = "prj_s4",
                MilestoneId = "ms_s4_rej",
                WorkPackageId = "wp_s4_rej",
                TaskCode = "TSK-REJ",
                Title = "Concreting & Finishes",
                Status = "InProgress",
                CompletionPct = 10,
                AssignedToUserId = "usr_s4_sup_rej",
                CreatedAt = Now,
                UpdatedAt = Now
            });
            db.Set<MilestoneClaim>().Add(new MilestoneClaim
            {
                Id = "clm_s4_adv_rej",
                ProjectId = "prj_s4",
                MilestoneId = "ms_s4_rej",
                ClaimNumber = "CLM-ADV-REJ",
                ClaimType = "MaterialAdvance",
                BaseAmountMinorUnits = 250_000_00L,
                TotalClaimedMinorUnits = 250_000_00L,
                Status = "Submitted",
                SubmittedAt = Now,
                CreatedAt = Now,
                RowVersion = 1L
            });
            db.Set<OwnerDecisionItem>().Add(new OwnerDecisionItem
            {
                Id = "dec_s4_brand_rej",
                ProjectId = "prj_s4",
                DecisionCode = "DEC-S4-REJ",
                Title = "Master Bathroom Wall Tiles",
                Category = "Finishes",
                Description = "Pick tile brand",
                Status = "Pending",
                DueDate = new DateOnly(2027, 3, 1),
                CreatedAt = Now,
                RowVersion = 1L
            });
            db.Set<MaterialRequest>().AddRange(
                new MaterialRequest
                {
                    Id = "mr_s4_pm",
                    ProjectId = "prj_s4",
                    TaskId = "tsk_s4_rej",
                    RequestedByUserId = "usr_s4_sup_rej",
                    MaterialName = "Tails semnth",
                    Specification = "Urgent",
                    Unit = "Bags",
                    RequestedQty = 20m,
                    NeedByDate = new DateOnly(2027, 3, 1),
                    Status = "PendingPM",
                    RequiresOwnerSelection = false,
                    CreatedAt = Now
                },
                new MaterialRequest
                {
                    Id = "mr_s4_claim",
                    ProjectId = "prj_s4",
                    TaskId = "tsk_s4_rej",
                    RequestedByUserId = "usr_s4_sup_rej",
                    MaterialName = "River Sand",
                    Specification = "Washed river sand",
                    Unit = "Cubes",
                    RequestedQty = 6m,
                    NeedByDate = new DateOnly(2027, 3, 2),
                    Status = "PendingPM",
                    RequiresOwnerSelection = false,
                    LinkedClaimId = "clm_s4_adv_rej",
                    CreatedAt = Now
                },
                new MaterialRequest
                {
                    Id = "mr_s4_dec",
                    ProjectId = "prj_s4",
                    TaskId = "tsk_s4_rej",
                    RequestedByUserId = "usr_s4_sup_rej",
                    MaterialName = "Porcelain Tiles",
                    Specification = "Matte finish tiles",
                    Unit = "SqFt",
                    RequestedQty = 400m,
                    NeedByDate = new DateOnly(2027, 3, 5),
                    Status = "PendingPM",
                    RequiresOwnerSelection = true,
                    LinkedDecisionId = "dec_s4_brand_rej",
                    SelectionStatus = "PendingOwnerChoice",
                    CreatedAt = Now
                });
            await db.SaveChangesAsync();
        }

        var pmToken = await IssueSessionAsync(factory.Services, "usr_s4_pm", AccountCategories.ContractorPm);
        var supToken = await IssueSessionAsync(factory.Services, "usr_s4_sup_rej", AccountCategories.SiteSupervisor);
        var ownerToken = await IssueSessionAsync(factory.Services, "usr_s4_owner", AccountCategories.ProjectOwner);
        using var client = factory.CreateClient();

        // 1. PM directly rejects requisition
        var pmReject = await SendJsonAsync(client, HttpMethod.Post, "/v1/contractor/projects/prj_s4/procurement/requests/mr_s4_pm/review", pmToken, new
        {
            decision = "Reject",
            rejectionReason = "Sufficient bags already in site store"
        });
        Assert.Equal(HttpStatusCode.OK, pmReject.StatusCode);

        // 2. Owner rejects linked MaterialAdvance claim
        var ownerClaimReject = await SendJsonAsync(client, HttpMethod.Post, "/v1/owner/projects/prj_s4/claims/clm_s4_adv_rej/reject", ownerToken, new
        {
            reason = "Supplier quote too high"
        });
        Assert.Equal(HttpStatusCode.OK, ownerClaimReject.StatusCode);

        // 3. Owner rejects linked Brand Decision
        var ownerDecReject = await SendJsonAsync(client, HttpMethod.Post, "/v1/owner/projects/prj_s4/decisions/dec_s4_brand_rej/reject", ownerToken, new
        {
            reason = "Prefer matte finish options instead"
        });
        Assert.Equal(HttpStatusCode.OK, ownerDecReject.StatusCode);

        // 4. Site Supervisor fetches procurement and sees ALL THREE requisitions Rejected with reasons
        var supProc = await (await SendAsync(client, HttpMethod.Get, "/v1/contractor/projects/prj_s4/procurement", supToken))
            .Content.ReadFromJsonAsync<JsonElement>();
        var reqs = supProc.GetProperty("requests").EnumerateArray().ToDictionary(x => x.GetProperty("id").GetString()!);

        Assert.Equal("Rejected", reqs["mr_s4_pm"].GetProperty("status").GetString());
        Assert.Equal("Sufficient bags already in site store", reqs["mr_s4_pm"].GetProperty("pmDecisionNotes").GetString());

        Assert.Equal("Rejected", reqs["mr_s4_claim"].GetProperty("status").GetString());
        Assert.Equal("Rejected by Owner: Supplier quote too high", reqs["mr_s4_claim"].GetProperty("pmDecisionNotes").GetString());

        Assert.Equal("Rejected", reqs["mr_s4_dec"].GetProperty("status").GetString());
        Assert.Equal("RejectedByOwner", reqs["mr_s4_dec"].GetProperty("selectionStatus").GetString());
        Assert.Equal("Rejected by Owner: Prefer matte finish options instead", reqs["mr_s4_dec"].GetProperty("pmDecisionNotes").GetString());
    }

    private static async Task SeedFinancialScenarioAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
        db.Users.AddRange(
            new User { Id = "usr_s4_owner", FullName = "Owner Four", Email = "own4@test.lk", Phone = "+94772000001", PasswordHash = "x", AccountCategory = AccountCategories.ProjectOwner, AccountState = AccountStates.Active, RegisteredAt = Now, TokenVersion = 1 },
            new User { Id = "usr_s4_pm", FullName = "PM Four", Email = "pm4@test.lk", Phone = "+94772000002", PasswordHash = "x", AccountCategory = AccountCategories.ContractorPm, AccountState = AccountStates.Active, OrganisationId = "org_s4", RegisteredAt = Now, TokenVersion = 1 });
        db.Organisations.Add(new Organisation
        {
            Id = "org_s4", OwnerPmUserId = "usr_s4_pm", LegalName = "S4 Builders", TradingName = "S4 Builders",
            BusinessRegNo = "BRN-S4", CidaGrade = "C1", LocationSummary = "Colombo", HeadOfficeAddress = "Colombo",
            ServiceCategories = ["Residential"], ServiceDistricts = ["Colombo"], VerificationState = "Verified",
            AccountStatus = "Active", CreatedAt = Now
        });
        db.Projects.Add(new Project
        {
            Id = "prj_s4", Title = "Finance Site", ProjectCode = "PRJ-S4", ProjectType = "Villa",
            Location = "Colombo", District = "Colombo", Status = "Active", OwnerUserId = "usr_s4_owner",
            AwardedContractorOrgId = "org_s4", ApprovedContractMinorUnits = 500_000_000L,
            BaselineBudgetMinorUnits = 500_000_000L, ExpectedCompletionDate = new DateOnly(2027, 6, 1),
            CreatedAt = Now, UpdatedAt = Now
        });
        db.Set<Agreement>().Add(new Agreement
        {
            Id = "agr_s4", ProjectId = "prj_s4", QuotationId = "q_s4", QuotationVersion = 1, OrgId = "org_s4",
            OwnerUserId = "usr_s4_owner", ContractRefNo = "CTR-S4", AgreedContractSumMinorUnits = 500_000_000L,
            RetentionPct = 5.00m, DefectLiabilityMonths = 12, ContractDocumentUrl = "buildzync://agr_s4",
            OwnerSigned = true, ContractorSigned = true, Status = "Activated", ActivatedAt = Now, CreatedAt = Now, UpdatedAt = Now
        });
        db.Set<OwnerDecisionItem>().Add(new OwnerDecisionItem
        {
            Id = "dec_s4", ProjectId = "prj_s4", DecisionCode = "DEC-S4-01", Title = "Floor Tiles",
            Description = "Select living area tile", Category = "Finishes",
            DueDate = new DateOnly(2027, 2, 1), Status = "Pending", CreatedAt = Now
        });
        db.Set<DecisionOption>().Add(new DecisionOption
        {
            Id = "opt_s4_upg", DecisionItemId = "dec_s4", OptionName = "Italian Porcelain 1200x600",
            Brand = "Lanka Tiles", ImageUrl = "https://cdn.buildzync.test/tile.jpg",
            UnitCostImpactMinorUnits = 15_000_000L, CreatedAt = Now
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
            builder.UseSetting("BuildZync:Session:Issuer", "https://step4.buildzync.test");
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
