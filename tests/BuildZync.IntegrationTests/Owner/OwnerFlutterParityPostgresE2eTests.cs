using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BuildZync.Api;
using BuildZync.Api.Authentication;
using BuildZync.Application.Identity;
using BuildZync.Application.Identity.Onboarding;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.Identity;
using BuildZync.Contracts.Modules.Tender.Proposed;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Procurement;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.ReferenceData;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Verifies exact Flutter mobile client DTOs, HTTP request shapes, response keys,
/// and live PostgreSQL 19 persistence across Owner pre-award, agreement lifecycle,
/// active workspace, notifications, deep links, handover, and verified reviews.
/// </summary>
[Collection("LivePostgresE2e")]
[Trait("Stakeholder", "Owner")]
public sealed class OwnerFlutterParityPostgresE2eTests
{
    private const string Issuer = "https://flutter-e2e.buildzync.test/auth";

    private sealed class CaptureSink : IOtpNotificationSink
    {
        public Dictionary<string, string> OtpByEmail { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task DeliverRegistrationOtpAsync(
            string email,
            string fullName,
            string code,
            DateTimeOffset expiresAt,
            CancellationToken cancellationToken = default)
        {
            OtpByEmail[email] = code;
            return Task.CompletedTask;
        }
    }

    [LocalPostgresE2eFact]
    public async Task Owner_Flutter_Client_End_To_End_Postgres_Parity_Passes()
    {
        var connection = Environment.GetEnvironmentVariable(EndToEndPostgresApiTests.ConnectionVariable)
            ?? throw new InvalidOperationException($"{EndToEndPostgresApiTests.ConnectionVariable} is required.");

        using var rsa = RSA.Create(3072);
        var keyPem = rsa.ExportPkcs8PrivateKeyPem();
        var capture = new CaptureSink();

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", connection);
            builder.UseSetting(SyntheticFixtureEnvironment.EnableConfigKey, "false");
            builder.UseSetting("BuildZync:Session:AllowedOrigins:0", "https://flutter-e2e.buildzync.test");
            builder.ConfigureServices(services =>
            {
                var devKeys = new DevelopmentUserSecretsSigningKeyProvider(keyPem);
                var devGate = new DevelopmentConfiguredSessionIssuanceGate(true);
                services.RemoveAll<IBuildZyncSigningKeyProvider>();
                services.RemoveAll<ISessionIssuanceGate>();
                services.RemoveAll<BuildZyncAccessTokenIssuer>();
                services.RemoveAll<IOtpNotificationSink>();
                services.AddSingleton<IBuildZyncSigningKeyProvider>(devKeys);
                services.AddSingleton<ISessionIssuanceGate>(devGate);
                services.AddSingleton(new BuildZyncAccessTokenIssuer(Issuer, devKeys, devGate));
                services.AddSingleton<IOtpNotificationSink>(capture);
                services.AddBuildZyncJwtBearerAuthentication(Issuer, devKeys);
            });
        });

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var now = DateTimeOffset.UtcNow;
        var pmId = $"usr_fpm_{suffix}";
        var orgId = $"org_f_{suffix}";
        var pmFam = $"fam_fpm_{suffix}";
        var ownerEmail = $"flutter-own-{suffix}@buildzync.test";

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            await db.Database.MigrateAsync();

            if (!await db.Set<ServiceCategory>().AnyAsync(c => c.Code == "RESIDENTIAL"))
            {
                db.Set<ServiceCategory>().Add(new ServiceCategory
                {
                    Id = $"cat_res_fl_{suffix}",
                    Code = "RESIDENTIAL",
                    NameEn = "Residential Construction",
                    NameTa = "குடியிருப்பு கட்டுமானம்",
                    NameSi = "නේවාසික ඉදිකිරීම්",
                    IconName = "home",
                    IsActive = true,
                    DisplayOrder = 1
                });
            }

            db.Users.Add(new User
            {
                Id = pmId,
                FullName = "Flutter Parity PM",
                Email = $"fpm-{suffix}@buildzync.test",
                Phone = "+94778880001",
                AccountCategory = AccountCategories.ContractorPm,
                AccountState = AccountStates.Active,
                RegisteredAt = now,
                LastLoginAt = now
            });
            db.Organisations.Add(new Organisation
            {
                Id = orgId,
                OwnerPmUserId = pmId,
                LegalName = $"Lanka Premier Builders {suffix} Pvt Ltd",
                TradingName = $"Premier Builders {suffix}",
                BusinessRegNo = $"PV-FL-{suffix}",
                CidaGrade = "C1",
                LocationSummary = "Colombo",
                HeadOfficeAddress = "Colombo 03",
                ServiceCategories = ["Residential"],
                ServiceDistricts = ["Colombo", "Gampaha"],
                ExperienceYears = 12,
                RatingAvg = null,
                ReviewCount = 0,
                VerificationState = "Verified",
                CreatedAt = now
            });
            await db.SaveChangesAsync();

            var pmUser = await db.Users.FirstAsync(u => u.Id == pmId);
            pmUser.OrganisationId = orgId;
            db.Set<OrganisationMembership>().Add(new OrganisationMembership
            {
                Id = $"om_fl_{suffix}",
                OrgId = orgId,
                UserId = pmId,
                MembershipRole = AccountCategories.ContractorPm,
                Status = "Active",
                JoinedAt = now,
                CreatedAt = now
            });
            db.Set<AuthSession>().Add(new AuthSession
            {
                Id = $"s_fpm_{suffix}",
                UserId = pmId,
                FamilyId = pmFam,
                RefreshTokenHash = $"hash_fpm_{suffix}",
                CreatedAt = now,
                ExpiresAt = now.AddHours(2),
                FamilyExpiresAt = now.AddDays(1),
                UserTokenVersion = 1,
                LastUsedAt = now
            });
            await db.SaveChangesAsync();
        }

        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // 1. AuthRemoteDataSource flow: register -> otp verify -> sign-in -> /v1/me
        var regRes = await anon.PostAsJsonAsync("/v1/auth/owner/register", new
        {
            fullName = "Flutter Test Owner",
            email = ownerEmail,
            password = "StrongPassword#2026!",
            phone = "+94771119988",
            address = "Colombo 07"
        });
        Assert.Equal(HttpStatusCode.Created, regRes.StatusCode);

        var otpCode = capture.OtpByEmail[ownerEmail];
        var verifyRes = await anon.PostAsJsonAsync("/v1/auth/mfa/verify", new
        {
            email = ownerEmail,
            code = otpCode,
            clientPlatform = "FlutterOwner"
        });
        Assert.Equal(HttpStatusCode.OK, verifyRes.StatusCode);
        var verifyJson = await ReadJsonAsync(verifyRes);
        var ownerAccessToken = verifyJson.TryGetProperty("accessToken", out var atEl)
            ? atEl.GetString()!
            : verifyJson.GetProperty("session").GetProperty("accessToken").GetString()!;
        var ownerUserId = verifyJson.TryGetProperty("userId", out var uidEl)
            ? uidEl.GetString()!
            : verifyJson.GetProperty("user").GetProperty("userId").GetString()!;

        using var owner = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        owner.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerAccessToken);

        var meRes = await owner.GetAsync("/v1/me");
        Assert.Equal(HttpStatusCode.OK, meRes.StatusCode);
        var meJson = await ReadJsonAsync(meRes);
        Assert.Equal(ownerEmail, meJson.GetProperty("email").GetString());

        // 2. Contractors, Matchmaker & Project Draft CRUD (including DELETE 204!)
        var matchRes = await owner.PostAsJsonAsync("/v1/owner/ai/contractor-match", new
        {
            district = "Colombo",
            projectType = "Residential"
        });
        Assert.Equal(HttpStatusCode.OK, matchRes.StatusCode);
        var matchJson = await ReadJsonAsync(matchRes);
        Assert.True(matchJson.TryGetProperty("candidates", out var candidates) && candidates.ValueKind == JsonValueKind.Array);

        var tempDraftRes = await owner.PostAsJsonAsync("/v1/owner/projects", new
        {
            title = $"Delete Me Draft {suffix}",
            district = "Colombo",
            location = "Nawala",
            projectType = "Residential"
        });
        Assert.Equal(HttpStatusCode.Created, tempDraftRes.StatusCode);
        var tempProjId = (await ReadJsonAsync(tempDraftRes)).GetProperty("projectId").GetString()!;
        var delDraftRes = await owner.DeleteAsync($"/v1/owner/projects/{tempProjId}");
        Assert.Equal(HttpStatusCode.NoContent, delDraftRes.StatusCode);

        // 3. Pre-Award AI Scope Draft & Budget Sanity (exact Flutter request & response shapes)
        var scopeRes = await owner.PostAsJsonAsync("/v1/owner/ai/scope-draft", new
        {
            projectType = "Residential (Two-Storey Villa)",
            district = "Colombo",
            location = "Colombo 07",
            estimatedAreaSqFt = 2500.0,
            finishTier = "Luxury",
            preferredLanguage = "en"
        });
        Assert.Equal(HttpStatusCode.OK, scopeRes.StatusCode);
        var scopeJson = await ReadJsonAsync(scopeRes);
        Assert.False(string.IsNullOrWhiteSpace(scopeJson.GetProperty("generatedScope").GetString()));
        Assert.True(scopeJson.GetProperty("keyItems").GetArrayLength() > 0);

        var budgetRes = await owner.PostAsJsonAsync("/v1/owner/ai/budget-sanity", new
        {
            projectType = "Residential",
            district = "Colombo",
            estimatedAreaSqFt = 2500.0,
            finishTier = "Semi-Luxury",
            budgetMinorUnits = 2500000000L
        });
        Assert.Equal(HttpStatusCode.OK, budgetRes.StatusCode);
        var budgetJson = await ReadJsonAsync(budgetRes);
        Assert.False(string.IsNullOrWhiteSpace(budgetJson.GetProperty("status").GetString()));
        Assert.True(budgetJson.GetProperty("benchmarkMinPerSqFtLkr").GetDouble() > 0);

        // 4. Create Project -> Tender (discloseBudget=false) -> Contractor Quote -> AI Compare & BOQ Risks -> Award -> Agreement -> Explain (locale only) -> Activate
        var draftRes = await owner.PostAsJsonAsync("/v1/owner/projects", new
        {
            title = $"Flutter Villa {suffix}",
            district = "Colombo",
            location = "Colombo 05",
            projectType = "Residential"
        });
        Assert.Equal(HttpStatusCode.Created, draftRes.StatusCode);
        var projId = (await ReadJsonAsync(draftRes)).GetProperty("projectId").GetString()!;

        var tenderRes = await owner.PostAsJsonAsync($"/v1/owner/projects/{projId}/tenders", new
        {
            mode = "DirectQuotation",
            contractorOrgIds = new[] { orgId },
            discloseBudget = false,
            submissionDeadline = DateOnly.FromDateTime(now.UtcDateTime.AddDays(7)).ToString("yyyy-MM-dd")
        });
        Assert.Equal(HttpStatusCode.Created, tenderRes.StatusCode);
        var tenderJson = await ReadJsonAsync(tenderRes);
        var invId = tenderJson.GetProperty("invitations")[0].GetProperty("invitationId").GetString()!;

        var tokenIssuer = factory.Services.GetRequiredService<BuildZyncAccessTokenIssuer>();
        var pmJwt = tokenIssuer.Issue(new TrustedSessionIdentity(pmId, AccountCategories.ContractorPm, AccountStates.Active, pmFam, false), now).Value;
        using var pm = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        pm.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pmJwt);

        Assert.Equal(HttpStatusCode.OK, (await pm.PostAsync($"/v1/contractor/tenders/{invId}/accept", null)).StatusCode);
        var qtRes = await pm.PostAsJsonAsync($"/v1/contractor/tenders/{invId}/quotes", new QuotationWriteRequest
        {
            ProposedDurationMonths = 10,
            PaymentTermsText = "20/30/30/20",
            ValidityDays = 45,
            ProposedStartDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(10)).ToString("yyyy-MM-dd"),
            EstimatedCompletionDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(310)).ToString("yyyy-MM-dd"),
            BoqLines =
            [
                new QuotationLineRequest
                {
                    ItemCode = "BOQ-01",
                    Description = "Reinforced Substructure",
                    Unit = "m3",
                    Quantity = "20",
                    RateMinorUnits = "120000",
                    AmountMinorUnits = "2400000",
                    SortOrder = 1
                }
            ]
        });
        Assert.Equal(HttpStatusCode.Created, qtRes.StatusCode);
        var qId = (await ReadJsonAsync(qtRes)).GetProperty("quotationId").GetString()!;

        using var subReq = new HttpRequestMessage(HttpMethod.Post, $"/v1/contractor/quotations/{qId}/submit");
        subReq.Headers.TryAddWithoutValidation("If-Match", "\"1\"");
        Assert.Equal(HttpStatusCode.OK, (await pm.SendAsync(subReq)).StatusCode);

        var cmpRes = await owner.PostAsync($"/v1/owner/projects/{projId}/ai/compare-quotations", null);
        Assert.Equal(HttpStatusCode.OK, cmpRes.StatusCode);
        var cmpJson = await ReadJsonAsync(cmpRes);
        Assert.True(
            cmpJson.TryGetProperty("summaryText", out _) &&
            cmpJson.TryGetProperty("comparisonHighlights", out _) &&
            cmpJson.TryGetProperty("recommendedInspectFirstId", out _));

        var riskRes = await owner.PostAsJsonAsync($"/v1/owner/quotations/{qId}/ai/boq-risks", new { });
        Assert.Equal(HttpStatusCode.OK, riskRes.StatusCode);
        var riskJson = await ReadJsonAsync(riskRes);
        Assert.True(
            riskJson.TryGetProperty("riskLevel", out _) &&
            riskJson.TryGetProperty("completenessScore", out _) &&
            riskJson.TryGetProperty("summaryText", out _) &&
            riskJson.TryGetProperty("riskAlerts", out _));

        // Award quote -> GET /agreement -> Explain (ONLY locale) -> Sign both -> Activate!
        var awRes = await owner.PostAsJsonAsync($"/v1/owner/projects/{projId}/award-quote", new
        {
            quotationId = qId,
            quotationVersion = 1
        });
        Assert.Equal(HttpStatusCode.Created, awRes.StatusCode);
        var awJson = await ReadJsonAsync(awRes);
        var agId = awJson.GetProperty("agreementId").GetString()!;
        var fp = awJson.GetProperty("fingerprint").GetString()!;

        var getAgRes = await owner.GetAsync($"/v1/owner/projects/{projId}/agreement");
        Assert.Equal(HttpStatusCode.OK, getAgRes.StatusCode);
        var getAgJson = await ReadJsonAsync(getAgRes);
        Assert.Equal(agId, getAgJson.GetProperty("agreementId").GetString());
        Assert.True(getAgJson.TryGetProperty("agreedAmountMinorUnits", out _));
        Assert.True(getAgJson.TryGetProperty("ownerConfirmation", out _));

        // Exact Flutter ExplainAgreement call (only sends {"locale": "si"})
        var expRes = await owner.PostAsJsonAsync($"/v1/owner/agreements/{agId}/ai/explain", new { locale = "si" });
        Assert.Equal(HttpStatusCode.OK, expRes.StatusCode);
        var expJson = await ReadJsonAsync(expRes);
        Assert.Equal("si", expJson.GetProperty("language").GetString());
        Assert.True(expJson.GetProperty("clauses").GetArrayLength() > 0);
        Assert.True(expJson.GetProperty("preSignChecklist").GetArrayLength() > 0);

        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsJsonAsync($"/v1/owner/agreements/{agId}/sign", new
        {
            expectedVersion = 1,
            expectedFingerprint = fp,
            expectedRowVersion = 1L
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await pm.PostAsJsonAsync($"/v1/contractor/agreements/{agId}/sign", new
        {
            expectedVersion = 1,
            expectedFingerprint = fp,
            expectedRowVersion = 2L
        })).StatusCode);
        var actRes = await owner.PostAsJsonAsync($"/v1/agreements/{agId}/activate", new { });
        Assert.Equal(HttpStatusCode.OK, actRes.StatusCode);
        var actJson = await ReadJsonAsync(actRes);
        Assert.Equal("ActiveConfirmed", actJson.GetProperty("status").GetString());
        Assert.Equal("active", actJson.GetProperty("flutterStatus").GetString());
        Assert.True(actJson.GetProperty("isProjectActivated").GetBoolean());

        // 5. Seed Active Workspace Artifacts on this freshly Activated project & exercise ALL WorkspaceRepositoryImpl endpoints!
        var msId = $"ms_fl_{suffix}";
        var taskId = $"tsk_fl_{suffix}";
        var docId = $"doc_fl_{suffix}";
        var docRevId = $"drev_fl_{suffix}";
        var claimRejId = $"clm_flrej_{suffix}";
        var decId = $"dec_fl_{suffix}";
        var notif1Id = $"ntf_fl1_{suffix}";
        var chatMsgId = $"cmsg_fl_{suffix}";

        using (var wsScope = factory.Services.CreateScope())
        {
            var db = wsScope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var wpId = $"wp_fl_{suffix}";
            var faDocId = $"fa_fld_{suffix}";
            var faEvId = $"fa_fle_{suffix}";
            var thrId = $"thr_fl_{suffix}";
            var hndId = $"hnd_fl_{suffix}";

            db.Set<WorkPackage>().Add(new WorkPackage
            {
                Id = wpId, ProjectId = projId, Code = "WP-FL", Title = "Structure", DisplayOrder = 1, CreatedAt = now
            });
            db.Set<Milestone>().Add(new Milestone
            {
                Id = msId, ProjectId = projId, WorkPackageId = wpId, Title = "Foundation", SequenceOrder = 1,
                WeightPercentage = 100m, TargetDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(30)),
                Status = "InProgress", PlannedAmountMinorUnits = 2400000L, TotalClaimableAmountMinorUnits = 2400000L, CreatedAt = now, RowVersion = 1
            });
            db.Set<ProjectTask>().Add(new ProjectTask
            {
                Id = taskId, ProjectId = projId, MilestoneId = msId, WorkPackageId = wpId, TaskCode = "FL-01",
                Title = "Pour Pile Caps", Status = "ReadyForInspection", CompletionPct = 100, PublishedToOwner = true,
                PlannedStartDate = DateOnly.FromDateTime(now.UtcDateTime), PlannedEndDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(5)),
                CreatedAt = now, UpdatedAt = now, RowVersion = 1
            });
            db.Set<FileAsset>().AddRange(
                new FileAsset { Id = faDocId, ProjectId = projId, OrgId = orgId, UploadedByUserId = pmId, ObjectKey = $"k/d_{suffix}.pdf", MimeType = "application/pdf", SizeBytes = 1024, Sha256 = new string('a', 64), AccessClass = "OwnerPublished", StorageState = "Active", CreatedAt = now },
                new FileAsset { Id = faEvId, ProjectId = projId, OrgId = orgId, UploadedByUserId = pmId, ObjectKey = $"k/e_{suffix}.jpg", MimeType = "image/jpeg", SizeBytes = 2048, Sha256 = new string('b', 64), AccessClass = "OwnerPublished", StorageState = "Active", CreatedAt = now });
            db.Set<TaskEvidence>().Add(new TaskEvidence
            {
                Id = $"ev_fl_{suffix}", TaskId = taskId, ProjectId = projId, FileAssetId = faEvId,
                SubmittedByUserId = pmId, EvidenceVersion = 1, ReviewState = "Published", PublishedByPmUserId = pmId, PublishedAt = now, CreatedAt = now
            });
            db.Set<TaskDefectEvent>().Add(new TaskDefectEvent
            {
                Id = $"tde_fl_{suffix}", TaskId = taskId, ProjectId = projId, RoundNo = 1, EventType = "IssueFlagged",
                ActorUserId = ownerUserId, IssueNote = "Minor honeycombing", EvidenceFileId = faEvId, CreatedAt = now
            });
            db.Set<ProjectDocument>().Add(new ProjectDocument
            {
                Id = docId, ProjectId = projId, Category = "Structural", Title = "Pile Cap Layout",
                DocCode = $"FL-STR-{suffix}", CurrentRevision = "Rev-01", FileUrl = "published/pile.pdf", Status = "Current",
                UploadedByUserId = pmId, RequiresOwnerAcknowledgement = true, OwnerPublicationStatus = "Published", CreatedAt = now, UpdatedAt = now
            });
            db.Set<DocumentRevision>().Add(new DocumentRevision
            {
                Id = docRevId, DocumentId = docId, ProjectId = projId, RevisionCode = "Rev-01", FileAssetId = faDocId,
                UploadedByUserId = pmId, ReviewState = "Published", PublicationState = "Published", PublishedByPmUserId = pmId, PublishedAt = now, CreatedAt = now
            });
            db.Set<MilestoneClaim>().Add(new MilestoneClaim
            {
                Id = claimRejId, ProjectId = projId, MilestoneId = msId, ClaimNumber = $"CLM-FL-{suffix}",
                ClaimType = "MilestoneProgress", BaseAmountMinorUnits = 500000L, TotalClaimedMinorUnits = 500000L,
                Status = "Submitted", SubmittedAt = now, CreatedAt = now
            });
            db.Set<OwnerDecisionItem>().Add(new OwnerDecisionItem
            {
                Id = decId, ProjectId = projId, DecisionCode = $"DEC-FL-{suffix}", Title = "Standard Concrete Spec",
                Description = "Approve Grade 30 ready-mix", Category = "Structural",
                DueDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(3)), Status = "Pending", CreatedAt = now
            });
            db.Set<ProjectChatThread>().Add(new ProjectChatThread
            {
                Id = thrId, ProjectId = projId, ThreadKind = "OwnerContractor", Visibility = "Shared", CreatedByUserId = ownerUserId, CreatedAt = now
            });
            db.Set<ProjectChatMessage>().Add(new ProjectChatMessage
            {
                Id = chatMsgId, ThreadId = thrId, ProjectId = projId, SenderUserId = pmId,
                BodyText = "Ready for slump test today.", SourceLocale = "en", SentAt = now
            });
            db.Set<Notification>().Add(new Notification
            {
                Id = notif1Id, RecipientUserId = ownerUserId, ProjectId = projId, Category = "Approvals",
                Title = "Inspection Ready", Body = "Pour Pile Caps published",
                DeepLinkRoute = $"/workspace/{projId}/progress", SourceEntityType = "taskEvidence",
                SourceEntityId = taskId, IsRead = false, CreatedAt = now
            });
            db.Set<BuildZync.Domain.Modules.Commercial.DigitalHandover>().Add(new BuildZync.Domain.Modules.Commercial.DigitalHandover
            {
                Id = hndId, ProjectId = projId, Status = "SubmittedToOwner", HandedOverByPmUserId = pmId,
                CompletionCertificateUrl = "published/coc.pdf", WarrantyDocsPackUrl = "published/warranty.pdf",
                SubmittedAt = now, CreatedAt = now
            });
            db.Set<HandoverEvent>().Add(new HandoverEvent
            {
                Id = $"hevt_fl_{suffix}", HandoverId = hndId, ProjectId = projId, EventType = "Published",
                ActorUserId = pmId, Reason = "Initial dossier", OccurredAt = now
            });
            await db.SaveChangesAsync();
        }

        // Verify ALL newly wired Flutter WorkspaceRepositoryImpl HTTP paths + DB state changes:
        var wsGet = await owner.GetAsync($"/v1/owner/projects/{projId}/workspace");
        Assert.Equal(HttpStatusCode.OK, wsGet.StatusCode);

        var revHist = await owner.GetAsync($"/v1/owner/projects/{projId}/tasks/{taskId}/rectification-history");
        Assert.Equal(HttpStatusCode.OK, revHist.StatusCode);
        Assert.Equal("issueFlagged", (await ReadJsonAsync(revHist)).GetProperty("items")[0].GetProperty("eventType").GetString());

        var evRevs = await owner.GetAsync($"/v1/owner/projects/{projId}/tasks/{taskId}/evidence-revisions");
        Assert.Equal(HttpStatusCode.OK, evRevs.StatusCode);
        var evRevsText = await evRevs.Content.ReadAsStringAsync();
        Assert.DoesNotContain($"k/e_{suffix}.jpg", evRevsText, StringComparison.Ordinal);

        var revList = await owner.GetAsync($"/v1/owner/projects/{projId}/documents/{docId}/revision-history");
        Assert.Equal(HttpStatusCode.OK, revList.StatusCode);
        Assert.Equal(1, (await ReadJsonAsync(revList)).GetProperty("items")[0].GetProperty("revisionNumber").GetInt32());
        var addCmt = await owner.PostAsJsonAsync($"/v1/owner/projects/{projId}/documents/{docId}/comments", new { comment = "Verify lap length", documentRevisionId = docRevId });
        Assert.Equal(HttpStatusCode.Created, addCmt.StatusCode);
        var cmtList = await owner.GetAsync($"/v1/owner/projects/{projId}/documents/{docId}/comments");
        Assert.Equal(HttpStatusCode.OK, cmtList.StatusCode);
        Assert.Equal("Verify lap length", (await ReadJsonAsync(cmtList)).GetProperty("items")[0].GetProperty("comment").GetString());
        var ackRev = await owner.PostAsync($"/v1/owner/projects/{projId}/documents/{docId}/revisions/{docRevId}/acknowledge", null);
        Assert.Equal(HttpStatusCode.OK, ackRev.StatusCode);
        Assert.True((await ReadJsonAsync(ackRev)).GetProperty("isAcknowledged").GetBoolean());
        var dlRev = await owner.GetAsync($"/v1/owner/projects/{projId}/documents/{docId}/revisions/{docRevId}/download");
        Assert.Equal(HttpStatusCode.OK, dlRev.StatusCode);
        Assert.True(Convert.FromBase64String((await ReadJsonAsync(dlRev)).GetProperty("contentBase64").GetString()!).Length > 0);

        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsJsonAsync($"/v1/owner/projects/{projId}/claims/{claimRejId}/reject", new { reason = "Upload concrete cube test" })).StatusCode);

        var varCr = await owner.PostAsJsonAsync($"/v1/owner/projects/{projId}/variations/scope-change", new
        {
            title = "Boundary Wall Gate Automation",
            workItem = "External",
            description = "Add motorized sliding gate motor",
            reason = "Owner convenience",
            desiredScheduleShiftDays = 2
        });
        Assert.Equal(HttpStatusCode.Created, varCr.StatusCode);
        var createdVarId = (await ReadJsonAsync(varCr)).GetProperty("id").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsJsonAsync($"/v1/owner/projects/{projId}/variations/{createdVarId}/clarify", new { clarificationNote = "24V DC backup" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsync($"/v1/owner/projects/{projId}/variations/{createdVarId}/withdraw", null)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsJsonAsync($"/v1/owner/projects/{projId}/decisions/{decId}/material-decision", new { approved = true, notes = "Approved Grade 30" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsJsonAsync($"/v1/owner/projects/{projId}/decisions/{decId}/advance-remittance", new { referenceNumber = $"ADV-FL-{suffix}", receiptName = "adv.pdf", amountMinorUnits = 150000L })).StatusCode);

        var trRes = await owner.PostAsJsonAsync($"/v1/owner/projects/{projId}/chat/translate", new { messageId = chatMsgId, targetLocale = "si" });
        Assert.Equal(HttpStatusCode.OK, trRes.StatusCode);
        Assert.Contains("සිංහල", (await ReadJsonAsync(trRes)).GetProperty("translatedText").GetString());
        var frmRes = await owner.PostAsJsonAsync($"/v1/owner/projects/{projId}/chat/formalize", new { draftText = "check rebar cover", targetLocale = "en" });
        Assert.Equal(HttpStatusCode.OK, frmRes.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace((await ReadJsonAsync(frmRes)).GetProperty("formalizedText").GetString()));

        // Deep-link security check (valid vs evil external vs cross-project) + notification list/read
        var nList = await owner.GetAsync($"/v1/owner/projects/{projId}/notifications");
        Assert.Equal(HttpStatusCode.OK, nList.StatusCode);
        Assert.Equal(1, (await ReadJsonAsync(nList)).GetProperty("items").GetArrayLength());
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"/v1/owner/projects/{projId}/notifications/resolve-deep-link?route=%2Fworkspace%2F{projId}%2Fprogress")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/v1/owner/projects/{projId}/notifications/resolve-deep-link?route=https%3A%2F%2Fevil.com")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/v1/owner/projects/{projId}/notifications/resolve-deep-link?route=%2Fworkspace%2Fforeign_proj%2Fprogress")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsync($"/v1/owner/notifications/{notif1Id}/read", null)).StatusCode);

        // Handover Dossier -> Return -> Events -> Acknowledge -> Review -> Assert Org Rating updated in PostgreSQL!
        var hndGet = await owner.GetAsync($"/v1/owner/projects/{projId}/handover");
        Assert.Equal(HttpStatusCode.OK, hndGet.StatusCode);
        var hndJson = await ReadJsonAsync(hndGet);
        Assert.True(hndJson.GetProperty("checklistItems").GetArrayLength() == 3);
        Assert.True(hndJson.GetProperty("warrantyDocuments").GetArrayLength() >= 1);
        Assert.Equal("warranty", hndJson.GetProperty("warrantyDocuments")[0].GetProperty("category").GetString());
        Assert.False(string.IsNullOrWhiteSpace(hndJson.GetProperty("warrantyDocuments")[0].GetProperty("documentType").GetString()));

        var hndRet = await owner.PostAsJsonAsync($"/v1/owner/projects/{projId}/handover/return-rectification", new { returnReason = "Add gate remote guide" });
        Assert.Equal(HttpStatusCode.OK, hndRet.StatusCode);
        Assert.Equal("returnedForCompletion", (await ReadJsonAsync(hndRet)).GetProperty("status").GetString());
        var hndEvts = await owner.GetAsync($"/v1/owner/projects/{projId}/handover/events");
        Assert.Equal(HttpStatusCode.OK, hndEvts.StatusCode);
        Assert.True((await ReadJsonAsync(hndEvts)).GetProperty("items").GetArrayLength() >= 2);

        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsync($"/v1/owner/projects/{projId}/handover/acknowledge", null)).StatusCode);
        var revRes = await owner.PostAsJsonAsync($"/v1/owner/projects/{projId}/reviews", new
        {
            overallRating = 5,
            punctualityRating = 5,
            qualityRating = 5,
            budgetRating = 5,
            comment = "Verified high-quality structural execution."
        });
        Assert.Equal(HttpStatusCode.OK, revRes.StatusCode);
        var revJson = await ReadJsonAsync(revRes);
        Assert.Equal(5.0, revJson.GetProperty("ownerRating").GetDouble());
        Assert.True(revJson.GetProperty("isReviewVerifiedByPlatform").GetBoolean());

        using (var verifyDbScope = factory.Services.CreateScope())
        {
            var db = verifyDbScope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var docCommentSaved = await db.Set<DocumentComment>().AnyAsync(c => c.ProjectId == projId && c.CommentText == "Verify lap length");
            var claimRejected = await db.Set<MilestoneClaim>().AnyAsync(c => c.Id == claimRejId && c.Status == "Rejected");
            var varWithdrawn = await db.Set<VariationRequest>().AnyAsync(v => v.Id == createdVarId && v.Status == "Withdrawn");
            var notifRead = await db.Set<Notification>().AnyAsync(n => n.Id == notif1Id && n.IsRead);
            var updatedOrg = await db.Organisations.FirstAsync(o => o.Id == orgId);
            var reviewSaved = await db.Set<ContractorReview>().AnyAsync(r => r.ProjectId == projId && r.OrgId == orgId && r.RatingOverall == 5);

            Assert.True(docCommentSaved);
            Assert.True(claimRejected);
            Assert.True(varWithdrawn);
            Assert.True(notifRead);
            Assert.True(reviewSaved);
            Assert.Equal(1, updatedOrg.ReviewCount);
            Assert.Equal(5.00m, updatedOrg.RatingAvg);
        }
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var raw = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(raw);
        return doc.RootElement.Clone();
    }
}
