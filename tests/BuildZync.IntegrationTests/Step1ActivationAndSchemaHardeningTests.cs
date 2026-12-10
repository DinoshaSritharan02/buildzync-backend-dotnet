using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using BuildZync.Api;
using BuildZync.Application.Abstractions;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Communications;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.FieldOperations;
using BuildZync.Domain.Modules.HandoverReviews;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Projects.OwnerDraft;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.Quotations;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using BuildZync.Infrastructure.Persistence.ActiveProject;
using BuildZync.Infrastructure.Persistence.AgreementLifecycle;
using BuildZync.Infrastructure.Workers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using DomainDailySiteReport = BuildZync.Domain.Modules.FieldOperations.DailySiteReport;
using DomainDigitalHandover = BuildZync.Domain.Modules.HandoverReviews.DigitalHandover;
using DomainChatMessage = BuildZync.Domain.Modules.Communications.ProjectChatMessage;
using DomainChatThread = BuildZync.Domain.Modules.Communications.ProjectChatThread;
using DbDailySiteReport = BuildZync.Domain.Modules.Workforce.DailySiteReport;
using DbDigitalHandover = BuildZync.Domain.Modules.Commercial.DigitalHandover;
using DbChatMessage = BuildZync.Domain.Modules.Commercial.ProjectChatMessage;

namespace BuildZync.IntegrationTests;

public sealed class Step1ActivationAndSchemaHardeningTests
{
    private const string ModelOnlyConnection =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Dual_confirm_initializes_boq_milestones_dates_and_chat_synchronously_and_unnests_consumer()
    {
        var dbName = "step1_act_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName);
        using var client = factory.CreateClient();

        var ownerToken = await SeedUserAndSessionAsync(factory.Services, "usr_s1_owner", AccountCategories.ProjectOwner);
        var pmToken = await SeedUserAndSessionAsync(factory.Services, "usr_s1_pm", AccountCategories.ContractorPm, "org_s1");
        SeedBoqAgreementScenario(factory.Services);

        var confirmResp = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/owner/agreements/agr_s1/sign",
            ownerToken,
            new { expectedVersion = 1, expectedFingerprint = "fp_s1" });
        Assert.Equal(HttpStatusCode.OK, confirmResp.StatusCode);

        // Immediately (0ms, no outbox background delay needed) verify baseline WBS, BOQ milestones, dates, and chat thread
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
        var project = await db.Projects.AsNoTracking().SingleAsync(p => p.Id == "prj_s1");
        Assert.Equal("Active", project.Status);
        Assert.NotNull(project.StartDate);
        Assert.NotNull(project.ExpectedCompletionDate);
        Assert.True(project.ExpectedCompletionDate > project.StartDate);

        var wps = await db.Set<WorkPackage>().AsNoTracking().Where(w => w.ProjectId == "prj_s1").ToListAsync();
        Assert.Single(wps);

        var milestones = await db.Set<Milestone>().AsNoTracking()
            .Where(m => m.ProjectId == "prj_s1")
            .OrderBy(m => m.SequenceOrder)
            .ToListAsync();
        Assert.Equal(3, milestones.Count);
        Assert.Equal(["Site Earthworks & Footings", "RC Frame & Slab", "Roofing & Finishes"], milestones.Select(m => m.Title).ToArray());
        Assert.Equal(100.00m, milestones.Sum(m => m.WeightPercentage));
        Assert.Equal(3_000_000L, milestones.Sum(m => m.PlannedAmountMinorUnits));

        var threads = await db.Set<BuildZync.Domain.Modules.Commercial.ProjectChatThread>().AsNoTracking()
            .Where(t => t.ProjectId == "prj_s1" && t.ThreadKind == "OwnerAndPm")
            .ToListAsync();
        Assert.Single(threads);

        // Verify EfActiveProjectActivationConsumer unnested !hasMilestone: if WP existed beforehand without milestones, milestones still seed!
        db.Projects.Add(new Project
        {
            Id = "prj_s1_wp", Title = "Pre-WP", ProjectCode = "PRJ-S1-WP", ProjectType = "Villa",
            Location = "Galle", District = "Galle", Status = "Active", RequestedHandoverMonths = 6,
            OwnerUserId = "usr_s1_owner", AwardedContractorOrgId = "org_s1", ApprovedContractMinorUnits = 2_000_000L,
            CreatedAt = Now, UpdatedAt = Now
        });
        db.Set<WorkPackage>().Add(new WorkPackage
        {
            Id = "wp_pre", ProjectId = "prj_s1_wp", Code = "WP-PRE", Title = "Pre-created WP", DisplayOrder = 1, CreatedAt = Now
        });
        await db.SaveChangesAsync();

        var consumer = new EfActiveProjectActivationConsumer(db);
        var decision = await consumer.HandleProjectActivatedAsync(new ProjectActivationEventContractV1(
            EventId: "evt_pre_1", SchemaVersion: 1, ProjectId: "prj_s1_wp", AgreementId: "agr_missing",
            AgreementVersion: 1, QuotationId: string.Empty, QuotationVersion: 1, OccurredAt: Now));
        await db.SaveChangesAsync();
        Assert.True(decision.Accepted);
        var createdMilestones = await db.Set<Milestone>().AsNoTracking().Where(m => m.ProjectId == "prj_s1_wp").ToListAsync();
        Assert.Equal(4, createdMilestones.Count);
    }

    [Fact]
    public async Task AttachAgreementDocument_persists_pdf_sha256_and_poison_outbox_stops_at_max_attempts()
    {
        var dbName = "step1_pdf_outbox_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();

        await SeedUserAndSessionAsync(factory.Services, "usr_s1_owner2", AccountCategories.ProjectOwner);
        await SeedUserAndSessionAsync(factory.Services, "usr_s1_pm2", AccountCategories.ContractorPm, "org_s1b");
        db.Organisations.Add(new Organisation
        {
            Id = "org_s1b", OwnerPmUserId = "usr_s1_pm2", LegalName = "Org B", TradingName = "Org B",
            BusinessRegNo = "BRN-S1B", CidaGrade = "C1", LocationSummary = "Colombo", HeadOfficeAddress = "Colombo",
            ServiceCategories = ["Residential"], ServiceDistricts = ["Colombo"], VerificationState = "Verified", CreatedAt = Now
        });
        db.Projects.Add(new Project
        {
            Id = "prj_s1b", Title = "PDF Hash Test", ProjectCode = "PRJ-S1B", ProjectType = "Residential",
            Location = "Kandy", District = "Kandy", Status = OwnerDraftRules.StoredDraftStatus,
            OwnerUserId = "usr_s1_owner2", CreatedAt = Now, UpdatedAt = Now
        });
        var expectedPdfHash = Convert.ToHexString(SHA256.HashData("%PDF-1.4\ntest"u8.ToArray())).ToLowerInvariant();
        db.Set<FileAsset>().Add(new FileAsset
        {
            Id = "fa_agr_pdf", ProjectId = "prj_s1b", OrgId = "org_s1b", UploadedByUserId = "usr_s1_pm2",
            ObjectKey = "agreements/prj_s1b/contract.pdf", MimeType = "application/pdf", SizeBytes = 1024,
            Sha256 = expectedPdfHash, AccessClass = "OwnerShared", StorageState = "Active", CreatedAt = Now
        });
        db.Set<Agreement>().Add(new Agreement
        {
            Id = "agr_s1b", ProjectId = "prj_s1b", QuotationId = "qte_s1b", QuotationVersion = 1, OrgId = "org_s1b",
            OwnerUserId = "usr_s1_owner2", ContractRefNo = "CTR-S1B", AgreedContractSumMinorUnits = 1_000_000L,
            ContractDocumentUrl = "buildzync://agreements/agr_s1b/v1",
            Status = "PendingConfirmation", AgreementVersion = 1, DocumentSha256 = "old_placeholder_hash",
            CreatedAt = Now, UpdatedAt = Now, RowVersion = 1L
        });
        db.Set<ProjectActivationOutboxEvent>().Add(new ProjectActivationOutboxEvent
        {
            Id = "out_poison", EventId = "evt_poison", SchemaVersion = 1, ProjectId = "prj_s1b",
            AgreementId = "agr_s1b", AgreementVersion = 1, QuotationId = "qte_s1b", QuotationVersion = 1,
            PayloadJson = "{\"eventId\":\"evt_poison\"}", OccurredAt = Now, DeliveryAttempts = 0
        });
        await db.SaveChangesAsync();

        var lifecycle = scope.ServiceProvider.GetRequiredService<EfAgreementLifecycleService>();
        var wrongActor = new BuildZync.Application.Identity.ActorContext
        {
            UserId = "usr_unrelated",
            Role = BuildZync.Application.Identity.ActorRole.ContractorPm
        };
        var attachWrong = await lifecycle.AttachAgreementDocumentAsync(
            wrongActor, "agr_s1b", "fa_agr_pdf", "Contract.pdf", null, "req_1");
        Assert.False(attachWrong.Succeeded); // Unrelated user rejected

        var pmActor = new BuildZync.Application.Identity.ActorContext
        {
            UserId = "usr_s1_pm2",
            Role = BuildZync.Application.Identity.ActorRole.ContractorPm,
            OrganisationId = "org_s1b"
        };
        var attachOk = await lifecycle.AttachAgreementDocumentAsync(
            pmActor, "agr_s1b", "fa_agr_pdf", "Contract.pdf", null, "req_2");
        Assert.True(attachOk.Succeeded);
        Assert.Equal(expectedPdfHash, attachOk.Agreement!.DocumentSha256);

        // Test RecordDispatcherFailureAsync stops retries cleanly at MaxDeliveryAttempts = 5
        for (var i = 0; i < ProjectActivationOutboxDispatcher.MaxDeliveryAttempts; i++)
        {
            await lifecycle.RecordDispatcherFailureAsync("evt_poison");
        }
        var outboxRow = await db.Set<ProjectActivationOutboxEvent>().AsNoTracking().SingleAsync(e => e.EventId == "evt_poison");
        Assert.Equal(ProjectActivationOutboxDispatcher.MaxDeliveryAttempts, outboxRow.DeliveryAttempts);
    }

    [Fact]
    public async Task Column_unblocking_preserves_daily_report_photos_handover_warranty_url_and_chat_ai_json()
    {
        var dbName = "step1_cols_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();

        await SeedUserAndSessionAsync(factory.Services, "usr_s1_c", AccountCategories.ContractorPm, "org_s1c");
        var projId = Guid.NewGuid();
        var dbProjId = DbIdCodec.ToDbId(projId);
        var userGuid = DbIdCodec.ToGuid("usr_s1_c");
        var supId = Guid.NewGuid();
        db.Users.Add(new User
        {
            Id = DbIdCodec.ToDbId(supId), FullName = "Sup C", Email = "supc@test.lk", Phone = "+94770000011",
            PasswordHash = "x", AccountCategory = AccountCategories.SiteSupervisor, AccountState = AccountStates.Active,
            RegisteredAt = Now, TokenVersion = 1
        });
        db.Projects.Add(new Project
        {
            Id = dbProjId, Title = "Column Integrity", ProjectCode = "PRJ-COLS", ProjectType = "Commercial",
            Location = "Colombo", District = "Colombo", Status = "Active", OwnerUserId = "usr_s1_c",
            AwardedContractorOrgId = "org_s1c", CreatedAt = Now, UpdatedAt = Now
        });

        var reportId = Guid.NewGuid();
        db.Set<DbDailySiteReport>().Add(new DbDailySiteReport
        {
            Id = DbIdCodec.ToDbId(reportId), ProjectId = dbProjId, ReportDate = new DateOnly(2026, 12, 1),
            WeatherCondition = "SunnyClear", SiteSupervisorUserId = DbIdCodec.ToDbId(supId),
            SummaryOfWork = "Slab pour", LabourHeadcount = 10, Photos = "[\"photo_a.jpg\",\"photo_b.jpg\"]",
            Status = "Submitted", CreatedAt = Now, RowVersion = 1L
        });

        var hndId = Guid.NewGuid();
        db.Set<DbDigitalHandover>().Add(new DbDigitalHandover
        {
            Id = DbIdCodec.ToDbId(hndId), ProjectId = dbProjId, Status = "Draft",
            HandedOverByPmUserId = "usr_s1_c", WarrantyDocsPackUrl = "https://vault.example/warranty.pdf",
            CreatedAt = Now
        });
        await db.SaveChangesAsync();

        // 1. EfDailyReportWorkspace.Save must keep Photos intact and increment RowVersion
        var drWorkspace = scope.ServiceProvider.GetRequiredService<IDailyReportWorkspace>();
        drWorkspace.Save(new DomainDailySiteReport(
            Id: reportId, ProjectId: projId, ReportDate: new DateOnly(2026, 12, 1),
            SiteSupervisorUserId: supId, Status: DailyReportStatus.Reviewed, WeatherCondition: WeatherCondition.SunnyClear,
            SummaryOfWork: "Slab pour updated", LabourHeadcount: 12, VersionNo: 1, CreatedAt: Now, RowVersion: 2L));
        var savedReport = await db.Set<DbDailySiteReport>().AsNoTracking().SingleAsync(r => r.Id == DbIdCodec.ToDbId(reportId));
        Assert.Equal("[\"photo_a.jpg\",\"photo_b.jpg\"]", savedReport.Photos);
        Assert.Equal(2L, savedReport.RowVersion);

        // 2. EfHandoverWorkspace.Save must keep WarrantyDocsPackUrl intact
        var hndWorkspace = scope.ServiceProvider.GetRequiredService<IHandoverWorkspace>();
        hndWorkspace.Save(new DomainDigitalHandover(
            Id: hndId, ProjectId: projId, Status: HandoverStatus.SubmittedToOwner, PackageVersion: 2,
            HandedOverByPmUserId: userGuid, CompletionFileAssetId: null, WarrantyFileAssetId: null,
            KeysHandedOverDate: null, FinalPaymentCleared: false, ReturnReason: null,
            SubmittedAt: Now, AcceptedByOwnerAt: null, AcknowledgedByOwnerUserId: null,
            IsFinalLocked: false, RowVersion: 3L, CreatedAt: Now,
            Checklist: [new HandoverChecklistItem(Guid.NewGuid(), "chk-1", "Safety Certificate", true, true, Now)], PrivateDocuments: []));
        var savedHnd = await db.Set<DbDigitalHandover>().AsNoTracking().SingleAsync(h => h.Id == DbIdCodec.ToDbId(hndId));
        Assert.Equal("https://vault.example/warranty.pdf", savedHnd.WarrantyDocsPackUrl);
        Assert.Equal(2, savedHnd.PackageVersion);
        Assert.Contains("Safety Certificate", savedHnd.ChecklistJson, StringComparison.Ordinal);

        // 3. EfChatWorkspace.SaveMessage stores ClientMetaJson without overwriting AiTranslationJson
        var chatWorkspace = scope.ServiceProvider.GetRequiredService<IChatWorkspace>();
        var threadId = Guid.NewGuid();
        chatWorkspace.SaveThread(
            new DomainChatThread(threadId, projId, ChatThreadKind.OwnerContractor, ChatThreadVisibility.OwnerAndPm, userGuid, Now),
            new ChatThreadMembership(threadId, projId, userGuid, ActorRole.ContractorPm, Now));
        var msgId = Guid.NewGuid();
        chatWorkspace.SaveMessage(
            new DomainChatMessage(msgId, threadId, projId, userGuid, "Concrete ready", "en", null, null, null, 7, 2, Now),
            []);
        var savedMsg = await db.Set<DbChatMessage>().AsNoTracking().SingleAsync(m => m.Id == DbIdCodec.ToDbId(msgId));
        Assert.Null(savedMsg.AiTranslationJson);
        Assert.Contains("\"sequenceNo\":7", savedMsg.ClientMetaJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Lifecycle_guard_blocks_pre_active_on_hold_completed_and_suspended_org_execution_mutations()
    {
        var dbName = "step1_guard_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName);
        using var client = factory.CreateClient();

        var ownerToken = await SeedUserAndSessionAsync(factory.Services, "usr_g_own", AccountCategories.ProjectOwner);
        var pmToken = await SeedUserAndSessionAsync(factory.Services, "usr_g_pm", AccountCategories.ContractorPm, "org_g");

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            db.Organisations.Add(new Organisation
            {
                Id = "org_g", OwnerPmUserId = "usr_g_pm", LegalName = "Guard Org", TradingName = "Guard Org",
                BusinessRegNo = "BRN-G", CidaGrade = "C1", LocationSummary = "Colombo", HeadOfficeAddress = "Colombo",
                ServiceCategories = ["Residential"], ServiceDistricts = ["Colombo"], VerificationState = "Verified",
                AccountStatus = "Active", CreatedAt = Now
            });
            db.Projects.AddRange(
                new Project { Id = "prj_g_draft", Title = "Draft", ProjectCode = "PRJ-GD", ProjectType = "House", Location = "Cmb", District = "Colombo", Status = "Tendering", OwnerUserId = "usr_g_own", AwardedContractorOrgId = "org_g", CreatedAt = Now, UpdatedAt = Now },
                new Project { Id = "prj_g_hold", Title = "Hold", ProjectCode = "PRJ-GH", ProjectType = "House", Location = "Cmb", District = "Colombo", Status = "OnHold", OwnerUserId = "usr_g_own", AwardedContractorOrgId = "org_g", CreatedAt = Now, UpdatedAt = Now },
                new Project { Id = "prj_g_done", Title = "Done", ProjectCode = "PRJ-GC", ProjectType = "House", Location = "Cmb", District = "Colombo", Status = "COMPLETED", OwnerUserId = "usr_g_own", AwardedContractorOrgId = "org_g", CreatedAt = Now, UpdatedAt = Now },
                new Project { Id = "prj_g_susp", Title = "Susp", ProjectCode = "PRJ-GS", ProjectType = "House", Location = "Cmb", District = "Colombo", Status = "Active", OwnerUserId = "usr_g_own", AwardedContractorOrgId = "org_g_susp", CreatedAt = Now, UpdatedAt = Now }
            );
            db.Organisations.Add(new Organisation
            {
                Id = "org_g_susp", OwnerPmUserId = "usr_g_pm_s", LegalName = "Susp Org", TradingName = "Susp Org",
                BusinessRegNo = "BRN-GS", CidaGrade = "C1", LocationSummary = "Colombo", HeadOfficeAddress = "Colombo",
                ServiceCategories = ["Residential"], ServiceDistricts = ["Colombo"], VerificationState = "Verified",
                AccountStatus = "Suspended", CreatedAt = Now
            });
            await db.SaveChangesAsync();
        }
        var suspPmToken = await SeedUserAndSessionAsync(factory.Services, "usr_g_pm_s", AccountCategories.ContractorPm, "org_g_susp");

        // Pre-activation Tendering -> 409 Conflict
        Assert.Equal(HttpStatusCode.Conflict, (await SendJsonAsync(client, HttpMethod.Post, "/v1/contractor/projects/prj_g_draft/milestones", pmToken, new { title = "Bad" })).StatusCode);
        // OnHold -> 409 Conflict
        Assert.Equal(HttpStatusCode.Conflict, (await SendJsonAsync(client, HttpMethod.Post, "/v1/contractor/projects/prj_g_hold/claims", pmToken, new { title = "Claim", baseAmountLkr = 1000 })).StatusCode);
        // Completed -> 409 Conflict
        Assert.Equal(HttpStatusCode.Conflict, (await SendJsonAsync(client, HttpMethod.Post, "/v1/owner/projects/prj_g_done/chat/messages", ownerToken, new { bodyText = "Post closure message" })).StatusCode);
        // Suspended Contractor Organisation -> 403 Forbidden
        Assert.Equal(HttpStatusCode.Forbidden, (await SendJsonAsync(client, HttpMethod.Post, "/v1/contractor/projects/prj_g_susp/milestones", suspPmToken, new { title = "Suspended" })).StatusCode);
    }

    [Fact]
    public async Task Background_workers_process_file_deletions_and_notification_outbox_attempts()
    {
        var dbName = "step1_workers_" + Guid.NewGuid().ToString("N");
        await using var factory = CreateFactory(dbName);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IObjectStorageService>();

        await SeedUserAndSessionAsync(factory.Services, "usr_w1", AccountCategories.ProjectOwner);
        await storage.PutBytesAsync("muster/prj_w/photo1.png", [1, 2, 3, 4], "image/png");
        db.Set<FileAsset>().Add(new FileAsset
        {
            Id = "fa_del_1", ProjectId = null, OrgId = null, UploadedByUserId = "usr_w1",
            ObjectKey = "muster/prj_w/photo1.png", MimeType = "image/png", SizeBytes = 4,
            Sha256 = new string('a', 64), AccessClass = "Internal", StorageState = "Active", CreatedAt = Now
        });
        db.Set<FileDeletionJob>().Add(new FileDeletionJob
        {
            Id = "fdj_1", FileAssetId = "fa_del_1", Reason = "MusterPurged", Status = "Queued", QueuedAt = Now
        });

        db.Set<Notification>().Add(new Notification
        {
            Id = "ntf_w1", RecipientUserId = "usr_w1", Category = "ProjectActivation",
            Title = "Test", Body = "Body", IsRead = false, CreatedAt = Now
        });
        db.Set<NotificationDeliveryAttempt>().Add(new NotificationDeliveryAttempt
        {
            Id = "nda_w1", NotificationId = "ntf_w1", Channel = "Email", AttemptNo = 1,
            Status = "Queued", AttemptedAt = Now
        });
        await db.SaveChangesAsync();

        var delWorker = new FileDeletionWorker(factory.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<FileDeletionWorker>.Instance);
        var jobBefore = await db.Set<FileDeletionJob>().AsNoTracking().SingleAsync(j => j.Id == "fdj_1");
        if (jobBefore.Status != "Completed")
        {
            var deletedCount = await delWorker.ProcessPendingJobsAsync(CancellationToken.None);
            Assert.Equal(1, deletedCount);
        }
        Assert.Null(await storage.TryReadBytesAsync("muster/prj_w/photo1.png"));
        Assert.Equal("Completed", (await db.Set<FileDeletionJob>().AsNoTracking().SingleAsync(j => j.Id == "fdj_1")).Status);
        Assert.Equal("Purged", (await db.Set<FileAsset>().AsNoTracking().SingleAsync(a => a.Id == "fa_del_1")).StorageState);

        var notifWorker = new NotificationOutboxDispatcher(factory.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<NotificationOutboxDispatcher>.Instance);
        var attemptBefore = await db.Set<NotificationDeliveryAttempt>().AsNoTracking().SingleAsync(n => n.Id == "nda_w1");
        if (attemptBefore.Status != "Sent")
        {
            var sentCount = await notifWorker.DispatchDueAttemptsAsync(CancellationToken.None);
            Assert.Equal(1, sentCount);
        }
        Assert.Equal("Sent", (await db.Set<NotificationDeliveryAttempt>().AsNoTracking().SingleAsync(n => n.Id == "nda_w1")).Status);
    }

    private static void SeedBoqAgreementScenario(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
        db.Organisations.Add(new Organisation
        {
            Id = "org_s1", OwnerPmUserId = "usr_s1_pm", LegalName = "Step1 Builders", TradingName = "Step1 Builders",
            BusinessRegNo = "BRN-S1", CidaGrade = "C1", LocationSummary = "Colombo", HeadOfficeAddress = "Colombo",
            ServiceCategories = ["Residential"], ServiceDistricts = ["Colombo"], VerificationState = "Verified", CreatedAt = Now
        });
        db.Projects.Add(new Project
        {
            Id = "prj_s1", OwnerUserId = "usr_s1_owner", Title = "BOQ Villa", ProjectCode = "PRJ-S1-01",
            ProjectType = "Villa", Location = "Colombo", District = "Colombo", Status = "AgreementPending",
            CurrentPhase = "AgreementPending", CreatedAt = Now, UpdatedAt = Now
        });
        db.Set<TenderRound>().Add(new TenderRound
        {
            Id = "rnd_s1", ProjectId = "prj_s1", OwnerUserId = "usr_s1_owner", Kind = "Competitive",
            Status = "Awarded", SubmissionDeadlineAt = Now.AddDays(7), ScopeVersion = 1, CreatedAt = Now
        });
        db.Set<TenderInvitation>().Add(new TenderInvitation
        {
            Id = "inv_s1", TenderRoundId = "rnd_s1", ProjectId = "prj_s1", OrgId = "org_s1",
            InvitedByUserId = "usr_s1_owner", TenderTitle = "Villa", TenderRefNo = "TND-S1", Status = "Accepted",
            SubmissionDeadline = new DateOnly(2027, 1, 1), CreatedAt = Now, UpdatedAt = Now
        });
        db.Set<Quotation>().Add(new Quotation
        {
            Id = "qte_s1", TenderInvitationId = "inv_s1", ProjectId = "prj_s1", OrgId = "org_s1",
            SubmittedByUserId = "usr_s1_pm", QuotationRefNo = "Q-S1", TotalBidMinorUnits = 3_000_000L,
            ProposedDurationMonths = 8, PaymentTermsText = "Milestone", ValidityDays = 30,
            Status = QuotationStatuses.Submitted, VersionNo = 1, CreatedAt = Now, UpdatedAt = Now, SubmittedAt = Now
        });
        db.Set<QuotationLineItem>().AddRange(
            new QuotationLineItem { Id = "qli_1", QuotationId = "qte_s1", ItemCode = "01", Description = "Site Earthworks & Footings", Unit = "lot", Quantity = 1, RateMinorUnits = 900_000, AmountMinorUnits = 900_000, SortOrder = 1 },
            new QuotationLineItem { Id = "qli_2", QuotationId = "qte_s1", ItemCode = "02", Description = "RC Frame & Slab", Unit = "lot", Quantity = 1, RateMinorUnits = 1_500_000, AmountMinorUnits = 1_500_000, SortOrder = 2 },
            new QuotationLineItem { Id = "qli_3", QuotationId = "qte_s1", ItemCode = "03", Description = "Roofing & Finishes", Unit = "lot", Quantity = 1, RateMinorUnits = 600_000, AmountMinorUnits = 600_000, SortOrder = 3 });
        db.Set<Agreement>().Add(new Agreement
        {
            Id = "agr_s1", ProjectId = "prj_s1", QuotationId = "qte_s1", QuotationVersion = 1, OrgId = "org_s1",
            OwnerUserId = "usr_s1_owner", ContractRefNo = "CTR-S1", AgreedContractSumMinorUnits = 3_000_000L,
            ContractDocumentUrl = "buildzync://agreements/agr_s1/v1",
            OwnerSigned = false, ContractorSigned = true, ContractorConfirmedByUserId = "usr_s1_pm", ContractorSignedAt = Now,
            Status = "ContractorConfirmed", AgreementVersion = 1, DocumentSha256 = "fp_s1", CreatedAt = Now, UpdatedAt = Now, RowVersion = 1L
        });
        db.SaveChanges();
    }

    private static WebApplicationFactory<Program> CreateFactory(string dbName) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnection);
            builder.UseSetting("BuildZync:Session:Issuer", "https://step1.buildzync.test");
            builder.UseSetting("BuildZync:Session:UseDevelopmentKey", "true");
            builder.UseSetting("BuildZync:Session:AllowEphemeralSigningKeyForTests", "true");
            builder.UseSetting("BuildZync:Session:EnableIssuance", "true");

            builder.ConfigureTestServices(services =>
            {
                var efInMemoryProvider = new ServiceCollection()
                    .AddEntityFrameworkInMemoryDatabase()
                    .BuildServiceProvider();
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
                    {
                        services.RemoveAt(i);
                    }
                }

                services.AddSingleton(dbOptions);
                services.AddScoped(sp => new BuildZyncDbContext(sp.GetRequiredService<DbContextOptions<BuildZyncDbContext>>()));
            });
        });

    private static async Task<string> SeedUserAndSessionAsync(IServiceProvider services, string userId, string category, string? orgId = null)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
        var familyId = "fam_" + userId;
        var now = DateTimeOffset.UtcNow;
        db.Users.Add(new User
        {
            Id = userId, FullName = userId, Email = $"{userId}@test.lk", Phone = "+94770000000",
            PasswordHash = "unused", AccountCategory = category, AccountState = AccountStates.Active,
            OrganisationId = orgId, RegisteredAt = now, TokenVersion = 1
        });
        db.Set<AuthSession>().Add(new AuthSession
        {
            Id = "ses_" + userId, UserId = userId, FamilyId = familyId, RefreshTokenHash = "hash_" + userId,
            CreatedAt = now, ExpiresAt = now.AddHours(4), FamilyExpiresAt = now.AddHours(8), ClientLabel = "Test"
        });
        await db.SaveChangesAsync();
        var issuer = scope.ServiceProvider.GetRequiredService<BuildZyncAccessTokenIssuer>();
        return issuer.Issue(new TrustedSessionIdentity(userId, category, AccountStates.Active, familyId, false), now).Value;
    }

    private static Task<HttpResponseMessage> SendJsonAsync(HttpClient client, HttpMethod method, string url, string token, object body)
    {
        var req = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(req);
    }
}
