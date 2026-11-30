using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BuildZync.Api;
using BuildZync.Api.Authentication;
using BuildZync.Api.Endpoints.Identity;
using BuildZync.Api.Endpoints.Tender;
using BuildZync.Application.Abstractions;
using BuildZync.Application.Identity.Onboarding;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.AdminGovernance;
using BuildZync.Contracts.Modules.Communications;
using BuildZync.Contracts.Modules.DecisionsVariations;
using BuildZync.Contracts.Modules.Documents;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Contracts.Modules.Finance;
using BuildZync.Contracts.Modules.HandoverReviews;
using BuildZync.Contracts.Modules.Identity;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Contracts.Modules.Procurement;
using BuildZync.Contracts.Modules.Tender.Proposed;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.HandoverReviews;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Procurement;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.ReferenceData;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit.Abstractions;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Full-surface live PostgreSQL end-to-end sweep covering every mapped endpoint in Program.cs
/// with EnableSyntheticFixtures=false, real EF Core/Npgsql persistence, and real JWT/MFA sessions.
/// Guarded by BUILDZYNC_E2E_POSTGRES_CONNECTION so offline unit test runs skip safely.
/// </summary>
[Collection("LivePostgresE2e")]
[Trait("Stakeholder", "Shared")]
public sealed class FullSurfacePostgresE2eTests(ITestOutputHelper output)
{
    public const string AuditReportPathEnvVar = "BUILDZYNC_E2E_AUDIT_REPORT_PATH";
    private const string Issuer = "https://sweep.buildzync.test/auth";
    private static readonly Regex ParamRegex = new(@"\{[^}]+\}", RegexOptions.Compiled);

    private sealed record ProbeRecord(
        string Verb,
        string RoutePattern,
        string ActualPath,
        int StatusCode,
        string Note);

    private sealed class AuditCaptureSink : IOtpNotificationSink, IAdminMfaChallengeDispatcher
    {
        public Dictionary<string, string> OtpByEmail { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> InviteTokenByEmail { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> AdminMfaByChallenge { get; } = new(StringComparer.Ordinal);

        public Task DeliverRegistrationOtpAsync(
            string email, string fullName, string code, DateTimeOffset expiresAt, CancellationToken cancellationToken = default)
        {
            OtpByEmail[email] = code;
            return Task.CompletedTask;
        }

        public Task DeliverStaffInvitationAsync(
            string email, string fullName, string organisationName, string role, string activationUrl, DateTimeOffset expiresAt, CancellationToken cancellationToken = default)
        {
            var idx = activationUrl.IndexOf("token=", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                var token = Uri.UnescapeDataString(activationUrl[(idx + 6)..]);
                InviteTokenByEmail[email] = token;
            }
            else if (activationUrl.LastIndexOf('/') is int slash && slash >= 0 && slash < activationUrl.Length - 1)
            {
                InviteTokenByEmail[email] = activationUrl[(slash + 1)..];
            }
            return Task.CompletedTask;
        }

        public ValueTask DispatchAsync(AdminMfaChallengeDispatch dispatch, CancellationToken cancellationToken = default)
        {
            AdminMfaByChallenge[dispatch.ChallengeId] = dispatch.OneTimeCode;
            return ValueTask.CompletedTask;
        }
    }

    [LocalPostgresE2eFact]
    public async Task All_Mapped_Endpoints_End_To_End_Postgres_Sweep()
    {
        var connection = Environment.GetEnvironmentVariable(EndToEndPostgresApiTests.ConnectionVariable)
            ?? throw new InvalidOperationException($"{EndToEndPostgresApiTests.ConnectionVariable} is required.");

        using var rsa = RSA.Create(3072);
        var keyPem = rsa.ExportPkcs8PrivateKeyPem();
        var capture = new AuditCaptureSink();

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", connection);
            builder.UseSetting(SyntheticFixtureEnvironment.EnableConfigKey, "false");
            builder.UseSetting("BuildZync:Storage:R2:Enabled", "false");
            builder.UseSetting("BuildZync:Session:AllowedOrigins:0", "https://sweep.buildzync.test");
            builder.ConfigureServices(services =>
            {
                var devKeys = new DevelopmentUserSecretsSigningKeyProvider(keyPem);
                var devGate = new DevelopmentConfiguredSessionIssuanceGate(true);
                services.RemoveAll<IBuildZyncSigningKeyProvider>();
                services.RemoveAll<ISessionIssuanceGate>();
                services.RemoveAll<BuildZyncAccessTokenIssuer>();
                services.RemoveAll<IOtpNotificationSink>();
                services.RemoveAll<IAdminMfaChallengeDispatcher>();
                services.AddSingleton<IBuildZyncSigningKeyProvider>(devKeys);
                services.AddSingleton<ISessionIssuanceGate>(devGate);
                services.AddSingleton(new BuildZyncAccessTokenIssuer(Issuer, devKeys, devGate));
                services.AddSingleton<IOtpNotificationSink>(capture);
                services.AddSingleton<IAdminMfaChallengeDispatcher>(capture);
                services.AddBuildZyncJwtBearerAuthentication(Issuer, devKeys);
            });
        });

        var records = new List<ProbeRecord>();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var now = DateTimeOffset.UtcNow;

        // GUID-backed entities (ActiveProject + AdminGovernance)
        var ownerGuid = Guid.NewGuid();
        var pmGuid = Guid.NewGuid();
        var supGuid = Guid.NewGuid();
        var sup2Guid = Guid.NewGuid();
        var adminGuid = Guid.NewGuid();
        var orgGuid = Guid.NewGuid();
        var projGuid = Guid.NewGuid();
        var wpGuid = Guid.NewGuid();
        var msGuid = Guid.NewGuid();
        var ms2Guid = Guid.NewGuid();
        var task1Guid = Guid.NewGuid();
        var task2Guid = Guid.NewGuid();
        var task3Guid = Guid.NewGuid();
        var task4Guid = Guid.NewGuid();
        var taskRectGuid = Guid.NewGuid();
        var fa2Guid = Guid.NewGuid();
        var ev2Guid = Guid.NewGuid();

        var ownerId = $"usr_{ownerGuid:N}";
        var pmId = $"usr_{pmGuid:N}";
        var supId = $"usr_{supGuid:N}";
        var sup2Id = $"usr_{sup2Guid:N}";
        var adminId = $"usr_{adminGuid:N}";
        var orgId = $"org_{orgGuid:N}";
        var guidProjectDbId = $"prj_{projGuid:N}";

        // Prefixed-string project & orgs for Operations, OwnerWorkspace, M2, AdminDirectory
        var strProjectId = $"prj_ops_{suffix}";
        var strMsId = $"ms_ops_{suffix}";
        var strTaskId = $"tsk_ops_{suffix}";
        var strClaimId = $"clm_ops_{suffix}";
        var strVarId = $"var_ops_{suffix}";
        var strDecisionId = $"dec_ops_{suffix}";
        var strDecisionOptId = $"dopt_ops_{suffix}";
        var strHandoverId = $"hnd_ops_{suffix}";
        var strOrg2Id = $"org_b_{suffix}";
        var strPm2Id = $"usr_pm2_{suffix}";
        var strNotifId = $"ntf_{suffix}";
        var strPmNotifId = $"ntf_pm_{suffix}";
        var strOwnerNotif1Id = $"ntf_own1_{suffix}";
        var strOwnerNotif2Id = $"ntf_own2_{suffix}";
        var strDocId = $"doc_ops_{suffix}";
        var strDocRevId = $"drev_ops_{suffix}";
        var faDocOpsId = $"fa_docops_{suffix}";
        var faTaskOpsId = $"fa_tskops_{suffix}";
        var evOpsId = $"ev_ops_{suffix}";
        var strClaimRejectId = $"clm_rej_{suffix}";
        var strDecStdId = $"dec_std_{suffix}";
        var strDecRejId = $"dec_rej_{suffix}";
        var strThreadId = $"thr_ops_{suffix}";
        var strChatMsgId = $"cmsg_ops_{suffix}";
        var strDeliveryAttemptId = $"nda_{suffix}";
        var strLinkedId = $"lid_{suffix}";
        var firstLoginId = $"usr_fl_{suffix}";
        var faVaultId = $"fa_vlt_{suffix}";
        var agGuidProjectGuid = Guid.NewGuid();
        var agGuidProjectId = $"agr_{agGuidProjectGuid:N}";

        var hasher = new Pbkdf2ContractorPasswordHasher();
        var ownerFam = $"fam_own_{suffix}";
        var pmFam = $"fam_pm_{suffix}";
        var supFam = $"fam_sup_{suffix}";
        var sup2Fam = $"fam_sup2_{suffix}";
        var admFam = $"fam_adm_{suffix}";

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            await db.Database.MigrateAsync();

            if (!await db.Set<ServiceCategory>().AnyAsync(c => c.Code == "RESIDENTIAL"))
            {
                db.Set<ServiceCategory>().Add(new ServiceCategory
                {
                    Id = $"cat_res_{suffix}",
                    Code = "RESIDENTIAL",
                    NameEn = "Residential",
                    NameTa = "Residential",
                    NameSi = "Residential",
                    IconName = "home",
                    IsActive = true,
                    DisplayOrder = 1
                });
            }

            var ownerUser = new User
            {
                Id = ownerId, FullName = "Sweep Owner", Email = $"sweep-owner-{suffix}@buildzync.test",
                Phone = "+94771110001", PasswordHash = hasher.HashPassword("OwnerPass#2026!"),
                AccountCategory = AccountCategories.ProjectOwner, AccountState = AccountStates.Active,
                PreferredLocale = "en", RegisteredAt = now, TokenVersion = 1
            };
            var pmUser = new User
            {
                Id = pmId, FullName = "Sweep Contractor PM", Email = $"sweep-pm-{suffix}@buildzync.test",
                Phone = "+94771110002", PasswordHash = hasher.HashPassword("PmPass#2026!"),
                AccountCategory = AccountCategories.ContractorPm, AccountState = AccountStates.Active,
                RegisteredAt = now, TokenVersion = 1
            };
            var pm2User = new User
            {
                Id = strPm2Id, FullName = "Sweep Contractor PM 2", Email = $"sweep-pm2-{suffix}@buildzync.test",
                Phone = "+94771110005", PasswordHash = hasher.HashPassword("PmPass#2026!"),
                AccountCategory = AccountCategories.ContractorPm, AccountState = AccountStates.Active,
                RegisteredAt = now, TokenVersion = 1
            };
            var supUser = new User
            {
                Id = supId, FullName = "Sweep Supervisor", Email = $"sweep-sup-{suffix}@buildzync.test",
                Phone = "+94771110003", PasswordHash = hasher.HashPassword("SupPass#2026!"),
                AccountCategory = AccountCategories.SiteSupervisor, AccountState = AccountStates.Active,
                RegisteredAt = now, TokenVersion = 1
            };
            var sup2User = new User
            {
                Id = sup2Id, FullName = "Sweep Supervisor 2", Email = $"sweep-sup2-{suffix}@buildzync.test",
                Phone = "+94771110006", PasswordHash = hasher.HashPassword("SupPass#2026!"),
                AccountCategory = AccountCategories.SiteSupervisor, AccountState = AccountStates.Active,
                RegisteredAt = now, TokenVersion = 1
            };
            var adminUser = new User
            {
                Id = adminId, FullName = "Sweep Admin", Email = $"sweep-admin-{suffix}@buildzync.test",
                Phone = "+94771110004", PasswordHash = hasher.HashPassword("AdminSecret#2026!"),
                AccountCategory = AccountCategories.PlatformAdmin, AccountState = AccountStates.Active,
                MfaEnabled = true, RegisteredAt = now, TokenVersion = 1
            };
            var firstLoginUser = new User
            {
                Id = firstLoginId, FullName = "First Login User", Email = $"sweep-fl-{suffix}@buildzync.test",
                Phone = "+94771110007", PasswordHash = hasher.HashPassword("TempPass#2026!"),
                AccountCategory = AccountCategories.SiteSupervisor, AccountState = AccountStates.Active,
                MustChangePassword = true, RegisteredAt = now, TokenVersion = 1
            };

            db.Users.AddRange(ownerUser, pmUser, pm2User, supUser, sup2User, adminUser, firstLoginUser);
            await db.SaveChangesAsync();

            var org1 = new Organisation
            {
                Id = orgId, OwnerPmUserId = pmId, LegalName = $"Sweep Builders {suffix} Pvt Ltd",
                TradingName = $"Sweep Builders {suffix}", BusinessRegNo = $"BRN-SWP-{suffix}",
                CidaGrade = "C3", LocationSummary = "Colombo", HeadOfficeAddress = "Colombo 03",
                ServiceCategories = ["Residential"], ServiceDistricts = ["Colombo"],
                ExperienceYears = 10, VerificationState = "Verified", CreatedAt = now
            };
            var org2 = new Organisation
            {
                Id = strOrg2Id, OwnerPmUserId = strPm2Id, LegalName = $"Sweep Firm B {suffix} Pvt Ltd",
                TradingName = $"Sweep Firm B {suffix}", BusinessRegNo = $"BRN-SWPB-{suffix}",
                CidaGrade = "C4", LocationSummary = "Kandy", HeadOfficeAddress = "Kandy",
                ServiceCategories = ["Residential"], ServiceDistricts = ["Kandy", "Colombo"],
                ExperienceYears = 6, VerificationState = "Verified", CreatedAt = now
            };
            db.Organisations.AddRange(org1, org2);
            await db.SaveChangesAsync();

            pmUser.OrganisationId = orgId;
            supUser.OrganisationId = orgId;
            sup2User.OrganisationId = orgId;
            firstLoginUser.OrganisationId = orgId;
            pm2User.OrganisationId = strOrg2Id;
            await db.SaveChangesAsync();

            db.Set<FileAsset>().Add(new FileAsset
            {
                Id = faVaultId, OrgId = orgId, UploadedByUserId = pmId,
                ObjectKey = $"orgs/{orgId}/vault/source_{suffix}.pdf", MimeType = "application/pdf",
                SizeBytes = 4096L, Sha256 = new string('c', 64), AccessClass = "ContractorPrivate",
                StorageState = "Active", CreatedAt = now
            });

            db.Set<OrganisationMembership>().AddRange(
                new OrganisationMembership { Id = $"om1_{suffix}", OrgId = orgId, UserId = pmId, MembershipRole = AccountCategories.ContractorPm, Status = "Active", JoinedAt = now, CreatedAt = now },
                new OrganisationMembership { Id = $"om2_{suffix}", OrgId = strOrg2Id, UserId = strPm2Id, MembershipRole = AccountCategories.ContractorPm, Status = "Active", JoinedAt = now, CreatedAt = now });

            db.Set<UserExternalIdentity>().Add(new UserExternalIdentity
            {
                Id = strLinkedId, UserId = ownerId, ProviderCode = "google",
                Issuer = "https://accounts.google.com", Subject = $"gsub_{suffix}",
                EmailAtLink = ownerUser.Email, LinkMethod = "GoogleSignIn", LinkStatus = "Active",
                LinkedAt = now, LastAuthenticatedAt = now
            });

            // 1. GUID ActiveProject
            db.Projects.Add(new Project
            {
                Id = guidProjectDbId, OwnerUserId = ownerId, AwardedContractorOrgId = orgId,
                Title = $"GUID Sweep Project {suffix}", ProjectCode = $"GSP-{suffix.ToUpperInvariant()}",
                ProjectType = "Residential", Location = "Colombo 07", District = "Colombo",
                ApprovedContractMinorUnits = 50_000_000L, Status = "Active", CurrentPhase = "Execution",
                CreatedAt = now, UpdatedAt = now
            });
            db.Set<ProjectMembership>().AddRange(
                new ProjectMembership { Id = $"pm_own_{suffix}", ProjectId = guidProjectDbId, UserId = ownerId, Role = AccountCategories.ProjectOwner, Status = "Active", CreatedAt = now },
                new ProjectMembership { Id = $"pm_pm_{suffix}", ProjectId = guidProjectDbId, UserId = pmId, OrgId = orgId, Role = AccountCategories.ContractorPm, Status = "Active", CreatedAt = now },
                new ProjectMembership { Id = $"pm_sup_{suffix}", ProjectId = guidProjectDbId, UserId = supId, OrgId = orgId, Role = AccountCategories.SiteSupervisor, Status = "Active", CreatedAt = now });
            db.Set<StaffAssignment>().Add(new StaffAssignment
            {
                Id = $"sa_g_{suffix}", OrgId = orgId, UserId = supId, ProjectId = guidProjectDbId,
                AssignedRole = AccountCategories.SiteSupervisor, AssignedByUserId = pmId, IsActive = true, AssignedAt = now
            });
            db.Set<WorkPackage>().Add(new WorkPackage { Id = wpGuid.ToString("D"), ProjectId = guidProjectDbId, Code = "WP-01", Title = "Substructure", DisplayOrder = 1, CreatedAt = now });
            db.Set<Milestone>().AddRange(
                new Milestone { Id = msGuid.ToString("D"), ProjectId = guidProjectDbId, WorkPackageId = wpGuid.ToString("D"), Title = "Foundation", SequenceOrder = 1, WeightPercentage = 50m, TargetDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(30)), Status = "InProgress", PlannedAmountMinorUnits = 10_000_000L, TotalClaimableAmountMinorUnits = 10_000_000L, CreatedAt = now, RowVersion = 1 },
                new Milestone { Id = ms2Guid.ToString("D"), ProjectId = guidProjectDbId, WorkPackageId = wpGuid.ToString("D"), Title = "Roofing", SequenceOrder = 2, WeightPercentage = 50m, TargetDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(60)), Status = "InProgress", PlannedAmountMinorUnits = 10_000_000L, TotalClaimableAmountMinorUnits = 10_000_000L, CreatedAt = now, RowVersion = 1 });
            db.Set<ProjectTask>().AddRange(
                new ProjectTask { Id = task1Guid.ToString("D"), ProjectId = guidProjectDbId, MilestoneId = msGuid.ToString("D"), WorkPackageId = wpGuid.ToString("D"), TaskCode = "T-01", Title = "Footing", Status = "NotStarted", PlannedStartDate = DateOnly.FromDateTime(now.UtcDateTime), PlannedEndDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(7)), CreatedAt = now, UpdatedAt = now, RowVersion = 1 },
                new ProjectTask { Id = task2Guid.ToString("D"), ProjectId = guidProjectDbId, MilestoneId = msGuid.ToString("D"), WorkPackageId = wpGuid.ToString("D"), TaskCode = "T-02", Title = "Column", Status = "ReadyForInspection", CompletionPct = 100, PublishedToOwner = true, AssignedToUserId = supId, PlannedStartDate = DateOnly.FromDateTime(now.UtcDateTime), PlannedEndDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(7)), CreatedAt = now, UpdatedAt = now, RowVersion = 1 },
                new ProjectTask { Id = task3Guid.ToString("D"), ProjectId = guidProjectDbId, MilestoneId = ms2Guid.ToString("D"), WorkPackageId = wpGuid.ToString("D"), TaskCode = "T-03", Title = "Beam", Status = "ReadyForInspection", CompletionPct = 100, PublishedToOwner = true, AssignedToUserId = supId, PlannedStartDate = DateOnly.FromDateTime(now.UtcDateTime), PlannedEndDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(7)), CreatedAt = now, UpdatedAt = now, RowVersion = 1 },
                new ProjectTask { Id = task4Guid.ToString("D"), ProjectId = guidProjectDbId, MilestoneId = ms2Guid.ToString("D"), WorkPackageId = wpGuid.ToString("D"), TaskCode = "T-04", Title = "Slab", Status = "NotStarted", PlannedStartDate = DateOnly.FromDateTime(now.UtcDateTime), PlannedEndDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(7)), CreatedAt = now, UpdatedAt = now, RowVersion = 1 },
                new ProjectTask { Id = taskRectGuid.ToString("D"), ProjectId = guidProjectDbId, MilestoneId = msGuid.ToString("D"), WorkPackageId = wpGuid.ToString("D"), TaskCode = "T-RECT", Title = "Rectification Task", Status = "NotStarted", PlannedStartDate = DateOnly.FromDateTime(now.UtcDateTime), PlannedEndDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(7)), CreatedAt = now, UpdatedAt = now, RowVersion = 1 });
            db.Set<FileAsset>().Add(new FileAsset
            {
                Id = fa2Guid.ToString("D"), ProjectId = guidProjectDbId, OrgId = orgId, UploadedByUserId = supId,
                ObjectKey = $"projects/{guidProjectDbId}/tasks/{task2Guid}/col.jpg", MimeType = "image/jpeg",
                SizeBytes = 2048L, Sha256 = new string('b', 64), AccessClass = "OwnerPublished",
                StorageState = "Active", CreatedAt = now
            });
            db.Set<TaskEvidence>().Add(new TaskEvidence
            {
                Id = ev2Guid.ToString("D"), TaskId = task2Guid.ToString("D"), ProjectId = guidProjectDbId,
                FileAssetId = fa2Guid.ToString("D"), SubmittedByUserId = supId, EvidenceVersion = 1,
                ReviewState = "Published", PublishedByPmUserId = pmId, PublishedAt = now, CreatedAt = now
            });
            var guidRndId = $"rnd_g_{suffix}";
            var guidInvId = $"inv_g_{suffix}";
            var guidQtId = $"qtn_g_{suffix}";
            db.Set<TenderRound>().Add(new TenderRound
            {
                Id = guidRndId, ProjectId = guidProjectDbId, OwnerUserId = ownerId,
                Kind = "PrivateTender", Status = "Closed", CreatedAt = now
            });
            db.Set<TenderInvitation>().Add(new TenderInvitation
            {
                Id = guidInvId, ProjectId = guidProjectDbId, OrgId = orgId, InvitedByUserId = ownerId,
                TenderTitle = "GUID Sweep Tender", TenderRefNo = $"TR-G-{suffix}", Status = "Awarded",
                SubmissionDeadline = DateOnly.FromDateTime(now.UtcDateTime.AddDays(7)),
                TenderRoundId = guidRndId, CreatedAt = now, UpdatedAt = now
            });
            db.Set<Quotation>().Add(new Quotation
            {
                Id = guidQtId, TenderInvitationId = guidInvId, ProjectId = guidProjectDbId, OrgId = orgId,
                SubmittedByUserId = pmId, QuotationRefNo = $"QT-G-{suffix}", TotalBidMinorUnits = 50_000_000L,
                ProposedDurationMonths = 12, PaymentTermsText = "Milestone", ValidityDays = 60,
                Status = "Awarded", ProposedStartDate = DateOnly.FromDateTime(now.UtcDateTime),
                EstimatedCompletionDate = DateOnly.FromDateTime(now.UtcDateTime.AddMonths(12)),
                SubmittedAt = now, CreatedAt = now, UpdatedAt = now
            });
            db.Set<Agreement>().Add(new Agreement
            {
                Id = agGuidProjectId, ProjectId = guidProjectDbId, QuotationId = guidQtId, OrgId = orgId,
                OwnerUserId = ownerId, ContractRefNo = $"CON-G-{suffix}",
                AgreedContractSumMinorUnits = 50_000_000L, ContractDocumentUrl = $"https://docs.buildzync.test/{agGuidProjectId}.pdf",
                OwnerSigned = true, OwnerSignedAt = now, ContractorSigned = true, ContractorSignedAt = now,
                Status = "Active", ActivatedAt = now, CreatedAt = now, UpdatedAt = now,
                AgreementVersion = 1, QuotationVersion = 1
            });

            // 2. String-ID Project for OwnerWorkspace + ContractorOperations + SupervisorOperations + AdminDirectory
            db.Projects.Add(new Project
            {
                Id = strProjectId, OwnerUserId = ownerId, AwardedContractorOrgId = orgId,
                Title = $"String Ops Project {suffix}", ProjectCode = $"SOP-{suffix.ToUpperInvariant()}",
                ProjectType = "Residential", Location = "Galle", District = "Galle",
                ApprovedContractMinorUnits = 20_000_000L, Status = "ACTIVE", CurrentPhase = "Execution",
                CreatedAt = now, UpdatedAt = now
            });
            var strWpId = $"wp_ops_{suffix}";
            db.Set<WorkPackage>().Add(new WorkPackage
            {
                Id = strWpId, ProjectId = strProjectId, Code = "WP-OPS", Title = "Ops Work Package",
                DisplayOrder = 1, CreatedAt = now
            });
            db.Set<Milestone>().Add(new Milestone
            {
                Id = strMsId, ProjectId = strProjectId, WorkPackageId = strWpId, Title = "Ops Slab", SequenceOrder = 1,
                WeightPercentage = 100m, TargetDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(20)),
                Status = "InProgress", PlannedAmountMinorUnits = 5_000_000L, TotalClaimableAmountMinorUnits = 5_000_000L, CreatedAt = now, RowVersion = 1
            });
            db.Set<ProjectTask>().Add(new ProjectTask
            {
                Id = strTaskId, ProjectId = strProjectId, MilestoneId = strMsId, WorkPackageId = strWpId, TaskCode = "OPS-01",
                Title = "Ops Blockwork", Status = "ReadyForInspection", CompletionPct = 100, PublishedToOwner = true,
                AssignedToUserId = supId, PlannedStartDate = DateOnly.FromDateTime(now.UtcDateTime),
                PlannedEndDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(5)), CreatedAt = now, UpdatedAt = now, RowVersion = 1
            });
            db.Set<MilestoneClaim>().Add(new MilestoneClaim
            {
                Id = strClaimId, ProjectId = strProjectId, MilestoneId = strMsId, ClaimNumber = $"CLM-{suffix}",
                ClaimType = "MilestoneProgress", BaseAmountMinorUnits = 1_000_000L, VariationAmountMinorUnits = 0L,
                TotalClaimedMinorUnits = 1_000_000L, Status = "Submitted", SubmittedAt = now, CreatedAt = now
            });
            db.Set<VariationRequest>().Add(new VariationRequest
            {
                Id = strVarId, ProjectId = strProjectId, RequestCode = $"VAR-{suffix}", Title = "Ops Extra Tile",
                Description = "Tile upgrade", CostImpactMinorUnits = 250_000L, TimeImpactDays = 2,
                InitiatorRole = "ContractorPM", InitiatorUserId = pmId, Status = "PendingOwner",
                OwnerApprovalStatus = "Pending", ContractorApprovalStatus = "Approved", CreatedAt = now
            });
            db.Set<OwnerDecisionItem>().Add(new OwnerDecisionItem
            {
                Id = strDecisionId, ProjectId = strProjectId, DecisionCode = $"DEC-{suffix}", Title = "Select Roof Tile",
                Description = "Choose vendor tile option", Category = "MaterialFinish",
                DueDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(10)), Status = "Pending", CreatedAt = now
            });
            db.Set<DecisionOption>().Add(new DecisionOption
            {
                Id = strDecisionOptId, DecisionItemId = strDecisionId, OptionName = "Terracotta A",
                Brand = "Lanka Tiles", ImageUrl = "https://cdn.buildzync.test/tile-a.jpg",
                UnitCostImpactMinorUnits = 0L, CreatedAt = now
            });
            db.Set<BuildZync.Domain.Modules.Commercial.DigitalHandover>().Add(new BuildZync.Domain.Modules.Commercial.DigitalHandover
            {
                Id = strHandoverId, ProjectId = strProjectId, Status = "SubmittedToOwner",
                HandedOverByPmUserId = pmId, SubmittedAt = now, CreatedAt = now
            });
            db.Set<BuildZync.Domain.Modules.Commercial.HandoverEvent>().Add(new BuildZync.Domain.Modules.Commercial.HandoverEvent
            {
                Id = $"hevt_ops_{suffix}", HandoverId = strHandoverId, ProjectId = strProjectId,
                EventType = "Published", ActorUserId = pmId, Reason = "Initial handover pack", OccurredAt = now
            });
            db.Set<FileAsset>().AddRange(
                new FileAsset
                {
                    Id = faDocOpsId, ProjectId = strProjectId, OrgId = orgId, UploadedByUserId = pmId,
                    ObjectKey = $"projects/{strProjectId}/docs/plan_{suffix}.pdf", MimeType = "application/pdf",
                    SizeBytes = 2048L, Sha256 = new string('d', 64), AccessClass = "OwnerPublished", StorageState = "Active", CreatedAt = now
                },
                new FileAsset
                {
                    Id = faTaskOpsId, ProjectId = strProjectId, OrgId = orgId, UploadedByUserId = supId,
                    ObjectKey = $"projects/{strProjectId}/tasks/{strTaskId}/ev_{suffix}.jpg", MimeType = "image/jpeg",
                    SizeBytes = 1024L, Sha256 = new string('e', 64), AccessClass = "OwnerPublished", StorageState = "Active", CreatedAt = now
                });
            db.Set<ProjectDocument>().Add(new ProjectDocument
            {
                Id = strDocId, ProjectId = strProjectId, Category = "Architectural", Title = "Ops Elevation Plan",
                DocCode = $"DOC-OPS-{suffix}", CurrentRevision = "Rev-01", FileUrl = "published/plan.pdf",
                Status = "Current", UploadedByUserId = pmId, RequiresOwnerAcknowledgement = true,
                OwnerPublicationStatus = "Published", CreatedAt = now, UpdatedAt = now
            });
            db.Set<DocumentRevision>().Add(new DocumentRevision
            {
                Id = strDocRevId, DocumentId = strDocId, ProjectId = strProjectId, RevisionCode = "Rev-01",
                FileAssetId = faDocOpsId, UploadedByUserId = pmId, ReviewState = "Published",
                PublicationState = "Published", PublishedByPmUserId = pmId, PublishedAt = now, CreatedAt = now
            });
            db.Set<TaskEvidence>().Add(new TaskEvidence
            {
                Id = evOpsId, TaskId = strTaskId, ProjectId = strProjectId, FileAssetId = faTaskOpsId,
                SubmittedByUserId = supId, EvidenceVersion = 1, ReviewState = "Published",
                PublishedByPmUserId = pmId, PublishedAt = now, CreatedAt = now
            });
            db.Set<TaskDefectEvent>().Add(new TaskDefectEvent
            {
                Id = $"tde_ops_{suffix}", TaskId = strTaskId, ProjectId = strProjectId, RoundNo = 1,
                EventType = "IssueFlagged", ActorUserId = ownerId, IssueNote = "Initial edge note",
                EvidenceFileId = faTaskOpsId, CreatedAt = now
            });
            db.Set<MilestoneClaim>().Add(new MilestoneClaim
            {
                Id = strClaimRejectId, ProjectId = strProjectId, MilestoneId = strMsId, ClaimNumber = $"CLMR-{suffix}",
                ClaimType = "MilestoneProgress", BaseAmountMinorUnits = 500_000L, VariationAmountMinorUnits = 0L,
                TotalClaimedMinorUnits = 500_000L, Status = "Submitted", SubmittedAt = now, CreatedAt = now
            });
            db.Set<OwnerDecisionItem>().AddRange(
                new OwnerDecisionItem
                {
                    Id = strDecStdId, ProjectId = strProjectId, DecisionCode = $"DECS-{suffix}", Title = "Steel Grade Standard",
                    Description = "Confirm BS4449 rebar spec", Category = "Structural",
                    DueDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(5)), Status = "Pending", CreatedAt = now
                },
                new OwnerDecisionItem
                {
                    Id = strDecRejId, ProjectId = strProjectId, DecisionCode = $"DECR-{suffix}", Title = "Paint Palette",
                    Description = "Choose exterior paint", Category = "Paint",
                    DueDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(5)), Status = "Pending", CreatedAt = now
                });
            db.Set<ProjectChatThread>().Add(new ProjectChatThread
            {
                Id = strThreadId, ProjectId = strProjectId, ThreadKind = "OwnerContractor", Visibility = "Shared",
                CreatedByUserId = ownerId, CreatedAt = now
            });
            db.Set<ProjectChatMessage>().Add(new ProjectChatMessage
            {
                Id = strChatMsgId, ThreadId = strThreadId, ProjectId = strProjectId, SenderUserId = pmId,
                BodyText = "Foundation rebar inspection ready at 10am.", SourceLocale = "en", SentAt = now
            });
            db.Set<Notification>().AddRange(
                new Notification
                {
                    Id = strNotifId, RecipientUserId = adminId, ProjectId = strProjectId, Category = "Verification",
                    Title = "Sweep Admin Notice", Body = "Review pending case", IsRead = false, CreatedAt = now
                },
                new Notification
                {
                    Id = strOwnerNotif1Id, RecipientUserId = ownerId, ProjectId = strProjectId, Category = "Approvals",
                    Title = "New Evidence Revision", Body = "Ops Blockwork evidence published",
                    DeepLinkRoute = $"/workspace/{strProjectId}/progress", SourceEntityType = "taskEvidence",
                    SourceEntityId = strTaskId, IsRead = false, CreatedAt = now
                },
                new Notification
                {
                    Id = strOwnerNotif2Id, RecipientUserId = ownerId, ProjectId = strProjectId, Category = "Documents",
                    Title = "Elevation Drawing Published", Body = "Rev-01 ready for review",
                    DeepLinkRoute = $"/workspace/{strProjectId}/documents", SourceEntityType = "document",
                    SourceEntityId = strDocId, IsRead = false, CreatedAt = now
                },
                new Notification
                {
                    Id = strPmNotifId, RecipientUserId = pmId, ProjectId = strProjectId, Category = "Approvals",
                    Title = "PM Payment Notice", Body = "Milestone claim notice ready",
                    DeepLinkRoute = $"/projects/{strProjectId}", SourceEntityType = "claim",
                    SourceEntityId = strClaimId, IsRead = false, CreatedAt = now
                });
            db.Set<NotificationDeliveryAttempt>().Add(new NotificationDeliveryAttempt
            {
                Id = strDeliveryAttemptId, NotificationId = strNotifId, Channel = "InApp", AttemptNo = 1,
                Status = "Failed", LastErrorCode = "TEMP", AttemptedAt = now
            });

            db.Set<AuthSession>().AddRange(
                Session($"s_o_{suffix}", ownerId, ownerFam, now, false),
                Session($"s_p_{suffix}", pmId, pmFam, now, false),
                Session($"s_p2_{suffix}", strPm2Id, $"fam_pm2_{suffix}", now, false),
                Session($"s_s_{suffix}", supId, supFam, now, false),
                Session($"s_s2_{suffix}", sup2Id, sup2Fam, now, false),
                Session($"s_a_{suffix}", adminId, admFam, now, true));

            await db.SaveChangesAsync();
        }

        var tokenIssuer = factory.Services.GetRequiredService<BuildZyncAccessTokenIssuer>();
        var ownerJwt = tokenIssuer.Issue(new TrustedSessionIdentity(ownerId, AccountCategories.ProjectOwner, AccountStates.Active, ownerFam, false), now).Value;
        var pmJwt = tokenIssuer.Issue(new TrustedSessionIdentity(pmId, AccountCategories.ContractorPm, AccountStates.Active, pmFam, false), now).Value;
        var pm2Jwt = tokenIssuer.Issue(new TrustedSessionIdentity(strPm2Id, AccountCategories.ContractorPm, AccountStates.Active, $"fam_pm2_{suffix}", false), now).Value;
        var supJwt = tokenIssuer.Issue(new TrustedSessionIdentity(supId, AccountCategories.SiteSupervisor, AccountStates.Active, supFam, false), now).Value;
        var sup2Jwt = tokenIssuer.Issue(new TrustedSessionIdentity(sup2Id, AccountCategories.SiteSupervisor, AccountStates.Active, sup2Fam, false), now).Value;
        var adminJwt = tokenIssuer.Issue(new TrustedSessionIdentity(adminId, AccountCategories.PlatformAdmin, AccountStates.Active, admFam, true), now).Value;

        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var owner = AuthedClient(factory, ownerJwt);
        using var pm = AuthedClient(factory, pmJwt);
        using var pm2 = AuthedClient(factory, pm2Jwt);
        using var sup = AuthedClient(factory, supJwt);
        using var sup2 = AuthedClient(factory, sup2Jwt);
        using var admin = AuthedClient(factory, adminJwt);

        // =========================================================================
        // 1. HEALTH & UTILITY
        // =========================================================================
        await ProbeAsync("GET /health", HttpMethod.Get, anon, "/health", records);
        await ProbeAsync("GET /health/db", HttpMethod.Get, anon, "/health/db", records);
        await ProbeAsync("GET /v1/active/modules", HttpMethod.Get, anon, "/v1/active/modules", records);
        await ProbeAsync("GET /v1/admin/modules", HttpMethod.Get, anon, "/v1/admin/modules", records);

        // =========================================================================
        // 2. AUTH & IDENTITY (Owner, Contractor, Supervisor, Admin, Google, Sessions)
        // =========================================================================
        var regOwnerEmail = $"newown-{suffix}@buildzync.test";
        await ProbeAsync("POST /v1/auth/owner/register", HttpMethod.Post, anon, "/v1/auth/owner/register", records,
            new OwnerRegisterRequest("New Sweep Owner", regOwnerEmail, "StrongPass#2026!", "+94772220001", "Colombo"));
        await ProbeAsync("POST /v1/auth/owner/resend-otp", HttpMethod.Post, anon, "/v1/auth/owner/resend-otp", records,
            new ContractorResendOtpRequest(regOwnerEmail));
        var ownerOtp = capture.OtpByEmail.GetValueOrDefault(regOwnerEmail, "000000");
        await ProbeAsync("POST /v1/auth/mfa/verify", HttpMethod.Post, anon, "/v1/auth/mfa/verify", records,
            new ContractorVerifyOtpRequest(Email: regOwnerEmail, Code: ownerOtp, ClientPlatform: "FlutterOwner"));

        var regPmEmail = $"newpm-{suffix}@buildzync.test";
        await ProbeAsync("POST /v1/auth/contractor/register", HttpMethod.Post, anon, "/v1/auth/contractor/register", records,
            new ContractorRegisterRequest("New Sweep PM", regPmEmail, "+94772220002", $"New Sweep Co {suffix} Pvt Ltd", "Colombo", "StrongPass#2026!", BusinessRegNo: $"BRN-NEW-{suffix}"));
        await ProbeAsync("POST /v1/auth/contractor/resend-otp", HttpMethod.Post, anon, "/v1/auth/contractor/resend-otp", records,
            new ContractorResendOtpRequest(regPmEmail));
        var pmOtp = capture.OtpByEmail.GetValueOrDefault(regPmEmail, "000000");
        await ProbeAsync("POST /v1/auth/mfa/verify", HttpMethod.Post, anon, "/v1/auth/mfa/verify", records,
            new ContractorVerifyOtpRequest(Email: regPmEmail, Code: pmOtp, ClientPlatform: "AngularContractor"));

        var signInOwnerRes = await ProbeAsync("POST /v1/auth/sign-in", HttpMethod.Post, anon, "/v1/auth/sign-in", records,
            new ContractorSignInRequest(regOwnerEmail, "StrongPass#2026!", "FlutterOwner"));
        var refreshToken = TryGetString(signInOwnerRes.Json, "refreshToken")
            ?? TryGetString(signInOwnerRes.Json, "session", "refreshToken");
        var freshAccess = TryGetString(signInOwnerRes.Json, "accessToken")
            ?? TryGetString(signInOwnerRes.Json, "session", "accessToken");
        using var freshOwnerClient = AuthedClient(factory, freshAccess ?? ownerJwt);

        await ProbeAsync("GET /v1/auth/me", HttpMethod.Get, freshOwnerClient, "/v1/auth/me", records);
        await ProbeAsync("GET /v1/me", HttpMethod.Get, owner, "/v1/me", records);
        await ProbeAsync("PATCH /v1/me", HttpMethod.Patch, owner, "/v1/me", records,
            new { fullName = "Sweep Owner Updated", district = "Kandy" });
        await ProbeAsync("GET /v1/me/linked-identities", HttpMethod.Get, owner, "/v1/me/linked-identities", records);
        await ProbeAsync("DELETE /v1/me/linked-identities/{identityId}", HttpMethod.Delete, owner, $"/v1/me/linked-identities/{strLinkedId}", records);

        await ProbeAsync("GET /v1/auth/session/csrf", HttpMethod.Get, anon, "/v1/auth/session/csrf", records,
            headers: new() { ["Origin"] = "https://sweep.buildzync.test" });
        if (!string.IsNullOrWhiteSpace(refreshToken))
        {
            await ProbeAsync("POST /v1/auth/session/refresh", HttpMethod.Post, anon, "/v1/auth/session/refresh", records,
                new RefreshSessionRequest(refreshToken));
        }
        else
        {
            await ProbeAsync("POST /v1/auth/session/refresh", HttpMethod.Post, anon, "/v1/auth/session/refresh", records,
                new RefreshSessionRequest("invalid"));
        }

        await ProbeAsync("GET /v1/me/sessions", HttpMethod.Get, freshOwnerClient, "/v1/me/sessions", records);
        await ProbeAsync("DELETE /v1/me/sessions", HttpMethod.Delete, freshOwnerClient, "/v1/me/sessions", records);
        await ProbeAsync("POST /v1/auth/sign-out", HttpMethod.Post, freshOwnerClient, "/v1/auth/sign-out", records);

        await ProbeAsync("POST /v1/auth/recovery/start", HttpMethod.Post, anon, "/v1/auth/recovery/start", records,
            new PasswordRecoveryStartRequest(regOwnerEmail));
        var recOtp = capture.OtpByEmail.GetValueOrDefault(regOwnerEmail, "000000");
        await ProbeAsync("POST /v1/auth/recovery/complete", HttpMethod.Post, anon, "/v1/auth/recovery/complete", records,
            new PasswordRecoveryCompleteRequest(regOwnerEmail, recOtp, "NewStrongPass#2026!"));

        // Admin Auth MFA sign-in -> verify
        var admSignRes = await ProbeAsync("POST /v1/auth/admin/sign-in", HttpMethod.Post, anon, "/v1/auth/admin/sign-in", records,
            new ContractorSignInRequest($"sweep-admin-{suffix}@buildzync.test", "AdminSecret#2026!"));
        var chId = TryGetString(admSignRes.Json, "challengeId") ?? string.Empty;
        var admCode = capture.OtpByEmail.GetValueOrDefault($"sweep-admin-{suffix}@buildzync.test", "000000");
        await ProbeAsync("POST /v1/auth/admin/mfa/verify", HttpMethod.Post, anon, "/v1/auth/admin/mfa/verify", records,
            new ContractorVerifyOtpRequest(ChallengeId: chId, Code: admCode));

        // Supervisor invite -> resend -> lookup -> accept -> first-login change password -> revoke
        var supInvEmail = $"inv-sup-{suffix}@buildzync.test";
        var supInvRes = await ProbeAsync("POST /v1/contractor/supervisors/invite", HttpMethod.Post, pm, "/v1/contractor/supervisors/invite", records,
            new CreateStaffInvitationRequest("Invited Sup", supInvEmail, "+94773330001", AccountCategories.SiteSupervisor, [guidProjectDbId]));
        await ProbeAsync("GET /v1/contractor/supervisors", HttpMethod.Get, pm, "/v1/contractor/supervisors", records);
        var supInvId = TryGetString(supInvRes.Json, "supervisor", "id") ?? string.Empty;
        await ProbeAsync("POST /v1/contractor/supervisors/{invitationId}/resend", HttpMethod.Post, pm, $"/v1/contractor/supervisors/{supInvId}/resend", records);
        var supToken = capture.InviteTokenByEmail.GetValueOrDefault(supInvEmail, "missing");
        await ProbeAsync("GET /v1/auth/supervisor-invitations/{token}", HttpMethod.Get, anon, $"/v1/auth/supervisor-invitations/{supToken}", records);
        var acceptInvRes = await ProbeAsync("POST /v1/auth/supervisor-invitations/accept", HttpMethod.Post, anon, "/v1/auth/supervisor-invitations/accept", records,
            new AcceptStaffInvitationRequest(supToken, "Invited Sup", "+94773330001", "SupInit#2026!"));
        var invitedUserId = TryGetString(acceptInvRes.Json, "userId") ?? TryGetString(acceptInvRes.Json, "session", "user", "id") ?? supId;
        _ = invitedUserId;
        await ProbeAsync("POST /v1/auth/first-login/change-password", HttpMethod.Post, anon, "/v1/auth/first-login/change-password", records,
            new FirstLoginChangePasswordRequest(firstLoginId, "SupFinal#2026!"));
        var supInv2Email = $"inv-sup2-{suffix}@buildzync.test";
        var supInv2Res = await ProbeAsync("POST /v1/contractor/supervisors/invite", HttpMethod.Post, pm, "/v1/contractor/supervisors/invite", records,
            new CreateStaffInvitationRequest("Revoke Sup", supInv2Email, "+94773330002", AccountCategories.SiteSupervisor, [guidProjectDbId]));
        var supInv2Id = TryGetString(supInv2Res.Json, "supervisor", "id") ?? supInvId;
        await ProbeAsync("POST /v1/contractor/supervisors/{targetId}/revoke", HttpMethod.Post, pm, $"/v1/contractor/supervisors/{supInv2Id}/revoke", records,
            new RevokeStaffAccessRequest("Role ended"));

        // Google OIDC endpoints (live Dev state: config+attempts DB ok; exchange/onboarding unconfigured live keys)
        await ProbeAsync("GET /v1/auth/google/config", HttpMethod.Get, anon, "/v1/auth/google/config", records);
        var gAttemptRes = await ProbeAsync("POST /v1/auth/google/attempts", HttpMethod.Post, anon, "/v1/auth/google/attempts", records,
            new GoogleAttemptRequest("FlutterOwner", GoogleWireCategories.Owner));
        var gAttemptId = TryGetString(gAttemptRes.Json, "attemptId") ?? "att_missing";
        var gState = TryGetString(gAttemptRes.Json, "state") ?? "st_missing";
        await ProbeAsync("POST /v1/auth/google/exchange", HttpMethod.Post, anon, "/v1/auth/google/exchange", records,
            new GoogleExchangeRequest(gAttemptId, gState, "FlutterOwner", new GoogleProofDto(IdToken: "unconfigured-dummy")));
        await ProbeAsync("POST /v1/auth/google/onboarding/complete", HttpMethod.Post, anon, "/v1/auth/google/onboarding/complete", records,
            new GoogleCompleteOnboardingRequest("unconfigured-dummy-ticket", "Google User", District: "Colombo", ClientPlatform: "FlutterOwner", UserCategory: AccountCategories.ProjectOwner));
        await ProbeAsync("POST /v1/me/linked-identities/google/attempts", HttpMethod.Post, owner, "/v1/me/linked-identities/google/attempts", records,
            new GoogleLinkAttemptRequest("FlutterOwner", CurrentPassword: "SweepPass#2026!"));
        await ProbeAsync("POST /v1/me/linked-identities/google/complete", HttpMethod.Post, owner, "/v1/me/linked-identities/google/complete", records,
            new GoogleLinkCompleteRequest(gAttemptId, gState, "FlutterOwner", new GoogleProofDto(IdToken: "unconfigured-dummy")));

        // =========================================================================
        // 3. CONTRACTOR COMPANY, PORTFOLIO, VERIFICATION & VAULT (19)
        // =========================================================================
        await ProbeAsync("GET /v1/contractor/company", HttpMethod.Get, pm, "/v1/contractor/company", records);
        await ProbeAsync("PATCH /v1/contractor/company", HttpMethod.Patch, pm, "/v1/contractor/company", records,
            new { tradingName = $"Sweep Builders {suffix}", bio = "Quality builds", experienceYears = 11 });
        var portRes = await ProbeAsync("POST /v1/contractor/company/portfolio", HttpMethod.Post, pm, "/v1/contractor/company/portfolio", records,
            new { title = "Colombo Villa", category = "Residential", completionYear = "2025" });
        var portId = TryGetString(portRes.Json, "id") ?? "pf_missing";
        await ProbeAsync("DELETE /v1/contractor/company/portfolio/{portfolioId}", HttpMethod.Delete, pm, $"/v1/contractor/company/portfolio/{portId}", records);

        var ver1Res = await ProbeAsync("POST /v1/contractor/company/verification", HttpMethod.Post, pm, "/v1/contractor/company/verification", records,
            new { cidaDocUrl = "https://files.example/cida.pdf", brnDocUrl = "https://files.example/brn.pdf", taxClearanceUrl = "https://files.example/tax.pdf" });
        await ProbeAsync("GET /v1/contractor/company/verification", HttpMethod.Get, pm, "/v1/contractor/company/verification", records);
        await ProbeAsync("GET /v1/contractor/company/verification-submissions", HttpMethod.Get, pm, "/v1/contractor/company/verification-submissions", records);
        var ver2Res = await ProbeAsync("POST /v1/contractor/company/verification-submissions", HttpMethod.Post, pm, "/v1/contractor/company/verification-submissions", records,
            new { cidaDocUrl = "https://files.example/cida2.pdf", brnDocUrl = "https://files.example/brn2.pdf" });
        var verSubId = TryGetString(ver2Res.Json, "id") ?? TryGetString(ver2Res.Json, "submissionId") ?? TryGetString(ver1Res.Json, "id") ?? "ver_missing";
        await ProbeAsync("GET /v1/contractor/company/service-categories", HttpMethod.Get, pm, "/v1/contractor/company/service-categories", records);

        // Company Vault (while org1 is still Verified!)
        await ProbeAsync("GET /v1/contractor/company/ai-vault", HttpMethod.Get, pm, "/v1/contractor/company/ai-vault", records);
        await ProbeAsync("PUT /v1/contractor/company/ai-vault", HttpMethod.Put, pm, "/v1/contractor/company/ai-vault", records,
            new { pricingStyle = "Balanced", baseRatePerSqFtLkr = 8500 });
        await ProbeAsync("POST /v1/contractor/company/ai-vault", HttpMethod.Post, pm, "/v1/contractor/company/ai-vault", records,
            new { pricingStyle = "Premium", baseRatePerSqFtLkr = 9500 });
        var vDocRes = await ProbeAsync("POST /v1/contractor/company/ai-vault/documents", HttpMethod.Post, pm, "/v1/contractor/company/ai-vault/documents", records,
            new { title = "Colombo 2025 BOQ", docType = "PastBOQ", mimeType = "application/pdf", fileName = "boq2025.pdf" });
        await ProbeAsync("GET /v1/contractor/company/ai-vault/documents", HttpMethod.Get, pm, "/v1/contractor/company/ai-vault/documents", records);
        var vDocId = TryGetString(vDocRes.Json, "id") ?? TryGetString(vDocRes.Json, "documentId") ?? "cdoc_missing";
        await ProbeAsync("POST /v1/contractor/company/ai-vault/query", HttpMethod.Post, pm, "/v1/contractor/company/ai-vault/query", records,
            new { question = "What is our tile rate?", maxCitations = 3 });
        await ProbeAsync("DELETE /v1/contractor/company/ai-vault/documents/{documentId}", HttpMethod.Delete, pm, $"/v1/contractor/company/ai-vault/documents/{vDocId}", records);

        await ProbeAsync("POST /v1/contractor/vault/ingest-plan", HttpMethod.Post, pm, "/v1/contractor/vault/ingest-plan", records,
            new { fileAssetId = faVaultId, documentTitle = "Labour Sheet", docType = "PastBOQ", mimeType = "application/pdf" });
        await ProbeAsync("POST /v1/contractor/vault/query", HttpMethod.Post, pm, "/v1/contractor/vault/query", records,
            new { question = "Typical concrete rate?" });

        // =========================================================================
        // 4. M2 DRAFTS, DIRECTORY, TENDERS, EXTENDED, QUOTES, AI, M3 AGREEMENTS
        // =========================================================================
        await ProbeAsync("GET /v1/public/contractors", HttpMethod.Get, anon, "/v1/public/contractors", records);
        await ProbeAsync("GET /v1/public/contractors/{organisationId}", HttpMethod.Get, anon, $"/v1/public/contractors/{orgId}", records);

        var draftRes = await ProbeAsync("POST /v1/owner/projects", HttpMethod.Post, owner, "/v1/owner/projects", records,
            new OwnerProjectWriteRequest { Title = $"M2 Draft {suffix}", District = "Colombo", Location = "Nugegoda", ProjectType = "Residential" });
        var m2ProjId = TryGetString(draftRes.Json, "projectId") ?? strProjectId;
        var m2ProjEtag = draftRes.Etag ?? "\"1\"";
        await ProbeAsync("GET /v1/owner/projects", HttpMethod.Get, owner, "/v1/owner/projects", records);
        await ProbeAsync("GET /v1/owner/projects/{projectId}", HttpMethod.Get, owner, $"/v1/owner/projects/{m2ProjId}", records);
        await ProbeAsync("PATCH /v1/owner/projects/{projectId}", HttpMethod.Patch, owner, $"/v1/owner/projects/{m2ProjId}", records,
            new OwnerProjectWriteRequest { Title = $"M2 Draft Edited {suffix}", District = "Colombo", Location = "Dehiwala", ProjectType = "Residential" },
            new() { ["If-Match"] = m2ProjEtag });
        await ProbeAsync("POST /v1/owner/projects/{projectId}/mark-tender-ready", HttpMethod.Post, owner, $"/v1/owner/projects/{m2ProjId}/mark-tender-ready", records, new { });
        await ProbeAsync("GET /v1/projects/{projectId}/status-history", HttpMethod.Get, owner, $"/v1/projects/{m2ProjId}/status-history", records);

        var attRes = await ProbeAsync("POST /v1/owner/projects/{projectId}/attachments", HttpMethod.Post, owner, $"/v1/owner/projects/{m2ProjId}/attachments", records,
            new { fileName = "floorplan.pdf", mimeType = "application/pdf", fileSizeBytes = 4096L, category = "Architectural" });
        await ProbeAsync("GET /v1/owner/projects/{projectId}/attachments", HttpMethod.Get, owner, $"/v1/owner/projects/{m2ProjId}/attachments", records);
        var attId = TryGetString(attRes.Json, "id") ?? "att_missing";

        await ProbeAsync("POST /v1/owner/saved-contractors", HttpMethod.Post, owner, "/v1/owner/saved-contractors", records,
            new { organisationId = orgId });
        await ProbeAsync("GET /v1/owner/saved-contractors", HttpMethod.Get, owner, "/v1/owner/saved-contractors", records);
        await ProbeAsync("DELETE /v1/owner/saved-contractors/{organisationId}", HttpMethod.Delete, owner, $"/v1/owner/saved-contractors/{orgId}", records);

        // Owner Advisory AI & M2 AI & Contractor AI Vault
        await ProbeAsync("POST /v1/owner/advisory/match", HttpMethod.Post, owner, "/v1/owner/advisory/match", records,
            new { projectId = m2ProjId, district = "Colombo", projectType = "Residential" });
        await ProbeAsync("POST /v1/owner/advisory/scope-draft", HttpMethod.Post, owner, "/v1/owner/advisory/scope-draft", records,
            new { projectId = m2ProjId, projectType = "Residential", district = "Colombo", location = "Dehiwala", ownerDescription = "2 storey villa" });
        await ProbeAsync("POST /v1/owner/advisory/budget-review", HttpMethod.Post, owner, "/v1/owner/advisory/budget-review", records,
            new { projectId = m2ProjId, projectType = "Residential", district = "Colombo", targetBudgetMinorUnits = "15000000" });
        await ProbeAsync("POST /v1/owner/ai/contractor-match", HttpMethod.Post, owner, "/v1/owner/ai/contractor-match", records,
            new { projectId = m2ProjId, district = "Colombo", projectType = "Residential" });
        await ProbeAsync("POST /v1/owner/ai/match-contractors", HttpMethod.Post, owner, "/v1/owner/ai/match-contractors", records,
            new { projectId = m2ProjId, district = "Colombo", projectType = "Residential" });
        await ProbeAsync("POST /v1/owner/ai/scope-draft", HttpMethod.Post, owner, "/v1/owner/ai/scope-draft", records,
            new { projectId = m2ProjId, projectType = "Residential", district = "Colombo", ownerDescription = "2 storey house" });
        await ProbeAsync("POST /v1/owner/ai/budget-sanity", HttpMethod.Post, owner, "/v1/owner/ai/budget-sanity", records,
            new { projectId = m2ProjId, projectType = "Residential", district = "Colombo", targetBudgetMinorUnits = "15000000" });
        await ProbeAsync("POST /v1/contractor/ai-vault/ingest", HttpMethod.Post, pm, "/v1/contractor/ai-vault/ingest", records,
            new { fileAssetId = faVaultId, documentTitle = "M2 Vault Doc", docType = "PastBOQ", mimeType = "application/pdf" });
        await ProbeAsync("POST /v1/contractor/ai-vault/query", HttpMethod.Post, pm, "/v1/contractor/ai-vault/query", records,
            new { question = "Tile price?" });

        // Tender issue -> Addenda -> Shared Doc -> Accept -> Decline -> Quotes -> Clarifications -> Reject/Select/Award -> Agreements!
        var deadlineStr = DateOnly.FromDateTime(now.UtcDateTime.AddDays(14)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var tenderRes = await ProbeAsync("POST /v1/owner/projects/{projectId}/tenders", HttpMethod.Post, owner, $"/v1/owner/projects/{m2ProjId}/tenders", records,
            new TenderIssueRequest { Mode = "Competitive", ContractorOrgIds = [orgId, strOrg2Id], SubmissionDeadline = deadlineStr });
        var tenderRoundId = TryGetString(tenderRes.Json, "tenderRoundId") ?? "rnd_missing";
        var inv1Id = TryArrayItemString(tenderRes.Json, "invitations", 0, "invitationId") ?? "inv1_missing";
        var inv2Id = TryArrayItemString(tenderRes.Json, "invitations", 1, "invitationId") ?? "inv2_missing";

        await ProbeAsync("GET /v1/owner/projects/{projectId}/tenders", HttpMethod.Get, owner, $"/v1/owner/projects/{m2ProjId}/tenders", records);
        await ProbeAsync("GET /v1/owner/tenders", HttpMethod.Get, owner, "/v1/owner/tenders", records);
        await ProbeAsync("POST /v1/owner/tenders/{tenderId}/addenda", HttpMethod.Post, owner, $"/v1/owner/tenders/{tenderRoundId}/addenda", records,
            new { noteText = "Use Grade 25 concrete" });
        await ProbeAsync("GET /v1/tenders/{tenderId}/addenda", HttpMethod.Get, owner, $"/v1/tenders/{tenderRoundId}/addenda", records);

        await ProbeAsync("GET /v1/contractor/tenders", HttpMethod.Get, pm, "/v1/contractor/tenders", records);
        await ProbeAsync("GET /v1/contractor/tenders/inbox", HttpMethod.Get, pm, "/v1/contractor/tenders/inbox", records);
        var readTenderRes = await ProbeAsync("GET /v1/contractor/tenders/{tenderId}", HttpMethod.Get, pm, $"/v1/contractor/tenders/{inv1Id}", records);
        var sharedDocId = TryArrayItemString(readTenderRes.Json, "documents", 0, "documentId");
        if (!string.IsNullOrWhiteSpace(sharedDocId))
        {
            await ProbeAsync("GET /v1/contractor/tenders/{tenderId}/documents/{documentId}", HttpMethod.Get, pm, $"/v1/contractor/tenders/{inv1Id}/documents/{sharedDocId}", records);
        }
        else
        {
            await ProbeAsync("GET /v1/contractor/tenders/{tenderId}/documents/{documentId}", HttpMethod.Get, pm, $"/v1/contractor/tenders/{inv1Id}/documents/doc_none", records);
        }

        await ProbeAsync("POST /v1/contractor/tenders/{tenderId}/acknowledge-addendum", HttpMethod.Post, pm, $"/v1/contractor/tenders/{inv1Id}/acknowledge-addendum", records);
        await ProbeAsync("POST /v1/contractor/tenders/{tenderId}/accept", HttpMethod.Post, pm, $"/v1/contractor/tenders/{inv1Id}/accept", records);
        await ProbeAsync("POST /v1/contractor/tenders/{tenderId}/decline", HttpMethod.Post, pm2, $"/v1/contractor/tenders/{inv2Id}/decline", records,
            new TenderDeclineRequest { Explanation = "At full capacity" });

        await ProbeAsync("POST /v1/contractor/projects/{projectId}/ai-estimator/generate-boq", HttpMethod.Post, pm, $"/v1/contractor/projects/{m2ProjId}/ai-estimator/generate-boq", records,
            new { assumptions = "Brick masonry", quantity = "100", rateMinorUnits = "12000" });
        await ProbeAsync("POST /v1/contractor/vault/boq-draft", HttpMethod.Post, pm, "/v1/contractor/vault/boq-draft", records,
            new { projectId = m2ProjId, assumptions = "Steel", quantity = "50", rateMinorUnits = "20000", invitationId = inv1Id });

        var quoteBody = new QuotationWriteRequest
        {
            ProposedDurationMonths = 8,
            PaymentTermsText = "Milestone 25/25/25/25",
            ValidityDays = 60,
            ProposedStartDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(20)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            EstimatedCompletionDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(260)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            BoqLines = [new QuotationLineRequest { ItemCode = "01", Description = "Excavation", Unit = "m3", Quantity = "10", RateMinorUnits = "150000", AmountMinorUnits = "1500000", SortOrder = 1 }]
        };
        var qRes = await ProbeAsync("POST /v1/contractor/tenders/{tenderId}/quotes", HttpMethod.Post, pm, $"/v1/contractor/tenders/{inv1Id}/quotes", records, quoteBody);
        var q1Id = TryGetString(qRes.Json, "quotationId") ?? "qtn_missing";
        var q1Etag = qRes.Etag ?? "\"1\"";
        await ProbeAsync("GET /v1/contractor/tenders/{tenderId}/quotes", HttpMethod.Get, pm, $"/v1/contractor/tenders/{inv1Id}/quotes", records);
        var qEditRes = await ProbeAsync("PATCH /v1/contractor/quotations/{quotationId}", HttpMethod.Patch, pm, $"/v1/contractor/quotations/{q1Id}", records,
            quoteBody, new() { ["If-Match"] = q1Etag });
        var q1Etag2 = qEditRes.Etag ?? "\"2\"";
        await ProbeAsync("POST /v1/contractor/quotations/{quotationId}/submit", HttpMethod.Post, pm, $"/v1/contractor/quotations/{q1Id}/submit", records,
            headers: new() { ["If-Match"] = q1Etag2 });

        var qRevRes = await ProbeAsync("POST /v1/contractor/quotations/{quotationId}/revisions", HttpMethod.Post, pm, $"/v1/contractor/quotations/{q1Id}/revisions", records);
        var q2Id = TryGetString(qRevRes.Json, "quotationId") ?? q1Id;
        var q2Etag = qRevRes.Etag ?? "\"1\"";
        await ProbeAsync("PUT /v1/contractor/quotations/{quotationId}", HttpMethod.Put, pm, $"/v1/contractor/quotations/{q2Id}", records,
            new { InvitationId = inv1Id, ProposedDurationMonths = 9, PaymentTermsText = "Updated", ValidityDays = 60, ProposedStartDate = quoteBody.ProposedStartDate, EstimatedCompletionDate = quoteBody.EstimatedCompletionDate, Lines = quoteBody.BoqLines },
            new() { ["If-Match"] = q2Etag });
        await ProbeAsync("GET /v1/contractor/quotations/{quotationId}", HttpMethod.Get, pm, $"/v1/contractor/quotations/{q2Id}", records);
        await ProbeAsync("GET /v1/contractor/tenders/{invitationId}/quotations", HttpMethod.Get, pm, $"/v1/contractor/tenders/{inv1Id}/quotations", records);
        await ProbeAsync("GET /v1/quotations/{quotationId}/boq-lines", HttpMethod.Get, pm, $"/v1/quotations/{q2Id}/boq-lines", records);
        await ProbeAsync("POST /v1/contractor/quotations/{quotationId}/submit", HttpMethod.Post, pm, $"/v1/contractor/quotations/{q2Id}/submit", records,
            headers: new() { ["If-Match"] = "\"2\"" });
        await ProbeAsync("POST /v1/contractor/quotations/{quotationId}/revise", HttpMethod.Post, pm, $"/v1/contractor/quotations/{q2Id}/revise", records,
            new { });
        await ProbeAsync("POST /v1/owner/quotations/{quotationId}/reject", HttpMethod.Post, owner, $"/v1/owner/quotations/{q2Id}/reject", records,
            new { reason = "Clarify provisional item" });

        await ProbeAsync("GET /v1/owner/projects/{projectId}/tenders/{tenderId}/quotes", HttpMethod.Get, owner, $"/v1/owner/projects/{m2ProjId}/tenders/{tenderRoundId}/quotes", records);
        await ProbeAsync("GET /v1/owner/projects/{projectId}/quotes", HttpMethod.Get, owner, $"/v1/owner/projects/{m2ProjId}/quotes", records);
        await ProbeAsync("GET /v1/owner/quotations/{quotationId}", HttpMethod.Get, owner, $"/v1/owner/quotations/{q2Id}", records);
        await ProbeAsync("GET /v1/owner/projects/{projectId}/tenders/{tenderId}/bids-comparison", HttpMethod.Get, owner, $"/v1/owner/projects/{m2ProjId}/tenders/{tenderRoundId}/bids-comparison", records);

        await ProbeAsync("POST /v1/tender-clarifications", HttpMethod.Post, owner, "/v1/tender-clarifications", records,
            new { quotationId = q2Id, messageText = "Please confirm concrete grade" });
        await ProbeAsync("GET /v1/tender-clarifications/{quotationId}", HttpMethod.Get, owner, $"/v1/tender-clarifications/{q2Id}", records);
        await ProbeAsync("GET /v1/tender-clarifications", HttpMethod.Get, owner, $"/v1/tender-clarifications?quotationId={q2Id}", records);

        await ProbeAsync("POST /v1/owner/projects/{projectId}/ai/compare-quotations", HttpMethod.Post, owner, $"/v1/owner/projects/{m2ProjId}/ai/compare-quotations", records);
        await ProbeAsync("POST /v1/owner/quotations/{quotationId}/ai/boq-risks", HttpMethod.Post, owner, $"/v1/owner/quotations/{q2Id}/ai/boq-risks", records, new { });

        // Select / Agreement Lifecycle
        var selRes = await ProbeAsync("POST /v1/owner/projects/{projectId}/tenders/{tenderId}/quotes/{quotationId}/select", HttpMethod.Post, owner,
            $"/v1/owner/projects/{m2ProjId}/tenders/{tenderRoundId}/quotes/{q2Id}/select", records,
            new { quotationVersion = 2, agreedContractSumMinorUnits = 1500000L });
        var agId = TryGetString(selRes.Json, "agreementId") ?? "agr_missing";
        var agFp = TryGetString(selRes.Json, "fingerprint");
        await ProbeAsync("GET /v1/agreements/{agreementId}", HttpMethod.Get, owner, $"/v1/agreements/{agId}", records);
        await ProbeAsync("POST /v1/agreements/{agreementId}/ai/explain", HttpMethod.Post, owner, $"/v1/agreements/{agId}/ai/explain", records,
            new { expectedVersion = 1 });
        await ProbeAsync("POST /v1/owner/agreements/{agreementId}/ai/explain", HttpMethod.Post, owner, $"/v1/owner/agreements/{agId}/ai/explain", records,
            new { expectedVersion = 1 });

        var retAgRes = await ProbeAsync("POST /v1/contractor/agreements/{agreementId}/return", HttpMethod.Post, pm, $"/v1/contractor/agreements/{agId}/return", records,
            new { expectedVersion = 1, reason = "Need retention change" });
        var agRv1 = TryGetString(retAgRes.Json, "rowVersion") ?? "2";
        var revAgRes = await ProbeAsync("POST /v1/owner/agreements/{agreementId}/revise", HttpMethod.Post, owner, $"/v1/owner/agreements/{agId}/revise", records,
            new { agreedContractSumMinorUnits = 1600000L, expectedRowVersion = long.TryParse(agRv1, out var rv1) ? rv1 : 2L });
        var agV2 = TryGetInt(revAgRes.Json, "version") ?? 2;
        var agFp2 = TryGetString(revAgRes.Json, "fingerprint") ?? agFp;
        var agRv2 = TryGetString(revAgRes.Json, "rowVersion") ?? "3";
        var ownSignRes = await ProbeAsync("POST /v1/owner/agreements/{agreementId}/sign", HttpMethod.Post, owner, $"/v1/owner/agreements/{agId}/sign", records,
            new { expectedVersion = agV2, expectedFingerprint = agFp2, expectedRowVersion = long.TryParse(agRv2, out var rv2) ? rv2 : 3L });
        var agRv3 = TryGetString(ownSignRes.Json, "rowVersion") ?? "4";
        await ProbeAsync("POST /v1/contractor/agreements/{agreementId}/sign", HttpMethod.Post, pm, $"/v1/contractor/agreements/{agId}/sign", records,
            new { expectedVersion = agV2, expectedFingerprint = agFp2, expectedRowVersion = long.TryParse(agRv3, out var rv3) ? rv3 : 4L });
        await ProbeAsync("GET /v1/contractor/tenders/{tenderId}/agreement", HttpMethod.Get, pm, $"/v1/contractor/tenders/{inv1Id}/agreement", records);

        // Secondary Draft Project for Extended Invitations + Cancel/Withdraw + Attachment Delete + Award alias
        var d2Res = await ProbeAsync("POST /v1/owner/projects", HttpMethod.Post, owner, "/v1/owner/projects", records,
            new OwnerProjectWriteRequest { Title = $"M2 Ext {suffix}", District = "Kandy", Location = "Peradeniya", ProjectType = "Residential" });
        var d2Id = TryGetString(d2Res.Json, "projectId") ?? m2ProjId;
        var d2AttRes = await ProbeAsync("POST /v1/owner/projects/{projectId}/attachments", HttpMethod.Post, owner, $"/v1/owner/projects/{d2Id}/attachments", records,
            new { fileName = "temp.pdf", mimeType = "application/pdf", fileSizeBytes = 1024L });
        var d2AttId = TryGetString(d2AttRes.Json, "id") ?? attId;
        await ProbeAsync("DELETE /v1/owner/projects/{projectId}/attachments/{attachmentId}", HttpMethod.Delete, owner, $"/v1/owner/projects/{d2Id}/attachments/{d2AttId}", records);

        var extInvRes = await ProbeAsync("POST /v1/owner/projects/{projectId}/invitations", HttpMethod.Post, owner, $"/v1/owner/projects/{d2Id}/invitations", records,
            new IssueTenderInvitationsRequest("Competitive", [orgId, strOrg2Id], DateOnly.FromDateTime(now.UtcDateTime.AddDays(10))));
        await ProbeAsync("GET /v1/owner/projects/{projectId}/invitations", HttpMethod.Get, owner, $"/v1/owner/projects/{d2Id}/invitations", records);
        var extRoundId = TryGetString(extInvRes.Json, "round", "id") ?? tenderRoundId;
        var extInv1Id = TryArrayItemString(extInvRes.Json, "invitations", 0, "id") ?? inv1Id;
        var extInv2Id = TryArrayItemString(extInvRes.Json, "invitations", 1, "id") ?? inv2Id;

        var extQRes = await ProbeAsync("POST /v1/contractor/tenders/{invitationId}/quotations", HttpMethod.Post, pm, $"/v1/contractor/tenders/{extInv1Id}/quotations", records,
            new { InvitationId = extInv1Id, ProposedDurationMonths = 6, PaymentTermsText = "Milestone", ValidityDays = 30, ProposedStartDate = quoteBody.ProposedStartDate, EstimatedCompletionDate = quoteBody.EstimatedCompletionDate, Lines = quoteBody.BoqLines });
        var extQId = TryGetString(extQRes.Json, "quotation", "id") ?? q2Id;
        await ProbeAsync("POST /v1/contractor/quotations/{quotationId}/submit", HttpMethod.Post, pm, $"/v1/contractor/quotations/{extQId}/submit", records,
            headers: new() { ["If-Match"] = "\"1\"" });
        await ProbeAsync("POST /v1/owner/projects/{projectId}/tenders/{tenderId}/quotes/{quotationId}/award", HttpMethod.Post, owner,
            $"/v1/owner/projects/{d2Id}/tenders/{extRoundId}/quotes/{extQId}/award", records,
            new { quotationVersion = 1, agreedContractSumMinorUnits = 1500000L });

        // Test remaining tender cancel/withdraw routes on 3rd & 4th draft rounds
        var d3Res = await ProbeAsync("POST /v1/owner/projects", HttpMethod.Post, owner, "/v1/owner/projects", records,
            new OwnerProjectWriteRequest { Title = $"M2 Cancel {suffix}", District = "Galle", Location = "Fort", ProjectType = "Residential" });
        var d3Id = TryGetString(d3Res.Json, "projectId") ?? d2Id;
        var rnd3Res = await ProbeAsync("POST /v1/owner/projects/{projectId}/tenders", HttpMethod.Post, owner, $"/v1/owner/projects/{d3Id}/tenders", records,
            new TenderIssueRequest { Mode = "Competitive", ContractorOrgIds = [orgId, strOrg2Id], SubmissionDeadline = deadlineStr });
        var rnd3Id = TryGetString(rnd3Res.Json, "tenderRoundId") ?? extRoundId;
        var rnd3Inv1 = TryArrayItemString(rnd3Res.Json, "invitations", 0, "invitationId") ?? extInv1Id;
        var rnd3Inv2 = TryArrayItemString(rnd3Res.Json, "invitations", 1, "invitationId") ?? extInv2Id;
        await ProbeAsync("POST /v1/owner/projects/{projectId}/tenders/{tenderId}/invitations/{invitationId}/withdraw", HttpMethod.Post, owner,
            $"/v1/owner/projects/{d3Id}/tenders/{rnd3Id}/invitations/{rnd3Inv1}/withdraw", records);
        await ProbeAsync("POST /v1/owner/tenders/{tenderId}/invitations/{invitationId}/cancel", HttpMethod.Post, owner,
            $"/v1/owner/tenders/{rnd3Id}/invitations/{rnd3Inv2}/cancel", records);
        await ProbeAsync("POST /v1/owner/tenders/{tenderId}/cancel", HttpMethod.Post, owner,
            $"/v1/owner/tenders/{rnd3Id}/cancel", records);

        var d4Res = await ProbeAsync("POST /v1/owner/projects", HttpMethod.Post, owner, "/v1/owner/projects", records,
            new OwnerProjectWriteRequest { Title = $"M2 Cancel4 {suffix}", District = "Galle", Location = "Unawatuna", ProjectType = "Residential" });
        var d4Id = TryGetString(d4Res.Json, "projectId") ?? d3Id;
        await ProbeAsync("POST /v1/owner/projects/{projectId}/tenders", HttpMethod.Post, owner, $"/v1/owner/projects/{d4Id}/tenders", records,
            new TenderIssueRequest { Mode = "DirectQuotation", ContractorOrgIds = [orgId], SubmissionDeadline = deadlineStr });
        await ProbeAsync("POST /v1/owner/projects/{projectId}/tenders/cancel", HttpMethod.Post, owner,
            $"/v1/owner/projects/{d4Id}/tenders/cancel", records);

        // New Flutter-connected M2/M3 routes: GET project agreement, award-quote, amendment-request, activate, DELETE draft
        await ProbeAsync("GET /v1/owner/projects/{projectId}/agreement", HttpMethod.Get, owner,
            $"/v1/owner/projects/{m2ProjId}/agreement", records);
        var d5Res = await ProbeAsync("POST /v1/owner/projects", HttpMethod.Post, owner, "/v1/owner/projects", records,
            new OwnerProjectWriteRequest { Title = $"M2 AwardAlias {suffix}", District = "Colombo", Location = "Rajagiriya", ProjectType = "Residential" });
        var d5Id = TryGetString(d5Res.Json, "projectId") ?? d2Id;
        var d5RndRes = await ProbeAsync("POST /v1/owner/projects/{projectId}/tenders", HttpMethod.Post, owner, $"/v1/owner/projects/{d5Id}/tenders", records,
            new TenderIssueRequest { Mode = "DirectQuotation", ContractorOrgIds = [orgId], SubmissionDeadline = deadlineStr });
        var d5InvId = TryArrayItemString(d5RndRes.Json, "invitations", 0, "invitationId") ?? extInv1Id;
        await ProbeAsync("POST /v1/contractor/tenders/{tenderId}/accept", HttpMethod.Post, pm, $"/v1/contractor/tenders/{d5InvId}/accept", records);
        var d5QRes = await ProbeAsync("POST /v1/contractor/tenders/{tenderId}/quotes", HttpMethod.Post, pm, $"/v1/contractor/tenders/{d5InvId}/quotes", records, quoteBody);
        var d5QId = TryGetString(d5QRes.Json, "quotationId") ?? q2Id;
        await ProbeAsync("POST /v1/contractor/quotations/{quotationId}/submit", HttpMethod.Post, pm, $"/v1/contractor/quotations/{d5QId}/submit", records,
            headers: new() { ["If-Match"] = "\"1\"" });
        var d5AwRes = await ProbeAsync("POST /v1/owner/projects/{projectId}/award-quote", HttpMethod.Post, owner,
            $"/v1/owner/projects/{d5Id}/award-quote", records, new { quotationId = d5QId, quotationVersion = 1 });
        var d5AgId = TryGetString(d5AwRes.Json, "agreementId") ?? agId;
        await ProbeAsync("POST /v1/owner/agreements/{agreementId}/amendment-request", HttpMethod.Post, owner,
            $"/v1/owner/agreements/{d5AgId}/amendment-request", records, new { amendmentReason = "Update waterproofing warranty clause" });
        var d5RevRes = await ProbeAsync("POST /v1/owner/agreements/{agreementId}/revise", HttpMethod.Post, owner,
            $"/v1/owner/agreements/{d5AgId}/revise", records, new { agreedContractSumMinorUnits = 1550000L, expectedRowVersion = 2L });
        var d5Fp = TryGetString(d5RevRes.Json, "fingerprint");
        await ProbeAsync("POST /v1/owner/agreements/{agreementId}/sign", HttpMethod.Post, owner,
            $"/v1/owner/agreements/{d5AgId}/sign", records, new { expectedVersion = 2, expectedFingerprint = d5Fp, expectedRowVersion = 3L });
        await ProbeAsync("POST /v1/contractor/agreements/{agreementId}/sign", HttpMethod.Post, pm,
            $"/v1/contractor/agreements/{d5AgId}/sign", records, new { expectedVersion = 2, expectedFingerprint = d5Fp, expectedRowVersion = 4L });
        await ProbeAsync("POST /v1/agreements/{agreementId}/activate", HttpMethod.Post, owner,
            $"/v1/agreements/{d5AgId}/activate", records);

        var dDelRes = await ProbeAsync("POST /v1/owner/projects", HttpMethod.Post, owner, "/v1/owner/projects", records,
            new OwnerProjectWriteRequest { Title = $"M2 Delete {suffix}", District = "Matara", Location = "Weligama", ProjectType = "Residential" });
        var dDelId = TryGetString(dDelRes.Json, "projectId") ?? "missing";
        await ProbeAsync("DELETE /v1/owner/projects/{projectId}", HttpMethod.Delete, owner, $"/v1/owner/projects/{dDelId}", records);

        // Admin Verification Review & Checklist & Decision + Evidence Preview -> Contractor Corrections (after M2 & Vault)
        await ProbeAsync("GET /v1/admin/verification-submissions", HttpMethod.Get, admin, "/v1/admin/verification-submissions", records);
        await ProbeAsync("GET /v1/admin/verification-submissions/{submissionId}", HttpMethod.Get, admin, $"/v1/admin/verification-submissions/{verSubId}", records);
        await ProbeAsync("PATCH /v1/admin/verification-submissions/{submissionId}/checklist", HttpMethod.Patch, admin, $"/v1/admin/verification-submissions/{verSubId}/checklist", records,
            new { code = "CIDA_LICENSE", @checked = true, notes = "Verified", expectedRowVersion = 1 });
        await ProbeAsync("POST /v1/admin/verification-submissions/{submissionId}/decision", HttpMethod.Post, admin, $"/v1/admin/verification-submissions/{verSubId}/decision", records,
            new { decision = "NeedsInformation", reason = "Upload high-res tax slip", expectedRowVersion = 2 });
        await ProbeAsync("GET /v1/admin/verification-submissions/{submissionId}/evidence/{fileId}/preview", HttpMethod.Get, admin, $"/v1/admin/verification-submissions/{verSubId}/evidence/verf_cida/preview", records);
        await ProbeAsync("POST /v1/contractor/company/verification-submissions/{submissionId}/corrections", HttpMethod.Post, pm, $"/v1/contractor/company/verification-submissions/{verSubId}/corrections", records,
            new { cidaDocUrl = "https://files.example/cida_hq.pdf", brnDocUrl = "https://files.example/brn_hq.pdf", notes = "Updated high-res" });

        // =========================================================================
        // 5. OWNER WORKSPACE + CONTRACTOR OPERATIONS + SUPERVISOR OPERATIONS (prj_...)
        // =========================================================================
        await ProbeAsync("GET /v1/owner/projects/{projectId}/workspace", HttpMethod.Get, owner, $"/v1/owner/projects/{strProjectId}/workspace", records);
        await ProbeAsync("POST /v1/owner/projects/{projectId}/tasks/{taskId}/flag-issue", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/tasks/{strTaskId}/flag-issue", records,
            new { version = 1, issueNote = "Check mortar joint" });
        await ProbeAsync("POST /v1/owner/projects/{projectId}/tasks/{taskId}/accept", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/tasks/{strTaskId}/accept", records,
            new { version = 2 });
        await ProbeAsync("POST /v1/owner/projects/{projectId}/milestones/{milestoneId}/reject-quality", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/milestones/{strMsId}/reject-quality", records,
            new { reason = "Fix minor edge" });
        await ProbeAsync("POST /v1/owner/projects/{projectId}/milestones/{milestoneId}/accept-quality", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/milestones/{strMsId}/accept-quality", records,
            new { reason = "Verified" });
        await ProbeAsync("POST /v1/owner/projects/{projectId}/claims/{claimId}/approve", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/claims/{strClaimId}/approve", records);
        var payOpsRes = await ProbeAsync("POST /v1/owner/projects/{projectId}/payments", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/payments", records,
            new { claimId = strClaimId, paymentRef = $"REF-OPS-{suffix}", paymentMethod = "BankTransfer", bankName = "BOC", amountPaidMinorUnits = 500000L, paymentDate = DateOnly.FromDateTime(now.UtcDateTime).ToString("yyyy-MM-dd") });
        var payOpsId = TryGetString(payOpsRes.Json, "id") ?? "pay_missing";
        await ProbeAsync("POST /v1/owner/projects/{projectId}/variations/{variationId}/decide", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/variations/{strVarId}/decide", records,
            new { approved = true, reason = "OK" });
        await ProbeAsync("POST /v1/owner/projects/{projectId}/decisions/{decisionId}/select", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/decisions/{strDecisionId}/select", records,
            new { selectedOptionId = strDecisionOptId, choiceNote = "Approved tile" });
        await ProbeAsync("POST /v1/owner/projects/{projectId}/chat/messages", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/chat/messages", records,
            new { bodyText = "Owner message to contractor" });
        await ProbeAsync("POST /v1/owner/projects/{projectId}/handover/acknowledge", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/handover/acknowledge", records);

        // Extended Owner Workspace endpoints (Flutter active-project parity)
        await ProbeAsync("GET /v1/owner/projects/{projectId}/tasks/{taskId}/rectification-history", HttpMethod.Get, owner, $"/v1/owner/projects/{strProjectId}/tasks/{strTaskId}/rectification-history", records);
        await ProbeAsync("GET /v1/owner/projects/{projectId}/tasks/{taskId}/evidence-revisions", HttpMethod.Get, owner, $"/v1/owner/projects/{strProjectId}/tasks/{strTaskId}/evidence-revisions", records);
        await ProbeAsync("GET /v1/owner/projects/{projectId}/notifications/revisions", HttpMethod.Get, owner, $"/v1/owner/projects/{strProjectId}/notifications/revisions", records);
        await ProbeAsync("POST /v1/owner/projects/{projectId}/notifications/revisions/{notificationId}/read", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/notifications/revisions/{strOwnerNotif1Id}/read", records);
        await ProbeAsync("GET /v1/owner/projects/{projectId}/notifications", HttpMethod.Get, owner, $"/v1/owner/projects/{strProjectId}/notifications", records);
        await ProbeAsync("POST /v1/owner/projects/{projectId}/notifications/{notificationId}/read", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/notifications/{strOwnerNotif2Id}/read", records);
        await ProbeAsync("POST /v1/owner/projects/{projectId}/notifications/read-all", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/notifications/read-all", records);
        await ProbeAsync("GET /v1/owner/projects/{projectId}/notifications/resolve-deep-link", HttpMethod.Get, owner, $"/v1/owner/projects/{strProjectId}/notifications/resolve-deep-link?route=%2Fworkspace%2F{strProjectId}%2Fdocuments", records);
        await ProbeAsync("GET /v1/owner/notifications", HttpMethod.Get, owner, "/v1/owner/notifications", records);
        await ProbeAsync("POST /v1/owner/notifications/{notificationId}/read", HttpMethod.Post, owner, $"/v1/owner/notifications/{strOwnerNotif1Id}/read", records);
        await ProbeAsync("POST /v1/owner/notifications/read-all", HttpMethod.Post, owner, "/v1/owner/notifications/read-all", records);
        await ProbeAsync("GET /v1/owner/notifications/resolve-deep-link", HttpMethod.Get, owner, $"/v1/owner/notifications/resolve-deep-link?route=%2Fworkspace%2F{strProjectId}%2Foverview", records);
        await ProbeAsync("GET /v1/owner/projects/{projectId}/documents/{documentId}/revision-history", HttpMethod.Get, owner, $"/v1/owner/projects/{strProjectId}/documents/{strDocId}/revision-history", records);
        await ProbeAsync("POST /v1/owner/projects/{projectId}/documents/{documentId}/comments", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/documents/{strDocId}/comments", records,
            new { comment = "Please confirm beam stirrup spacing.", documentRevisionId = strDocRevId });
        await ProbeAsync("GET /v1/owner/projects/{projectId}/documents/{documentId}/comments", HttpMethod.Get, owner, $"/v1/owner/projects/{strProjectId}/documents/{strDocId}/comments", records);
        await ProbeAsync("POST /v1/owner/projects/{projectId}/documents/{documentId}/revisions/{revisionId}/acknowledge", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/documents/{strDocId}/revisions/{strDocRevId}/acknowledge", records);
        await ProbeAsync("GET /v1/owner/projects/{projectId}/documents/{documentId}/revisions/{revisionId}/download", HttpMethod.Get, owner, $"/v1/owner/projects/{strProjectId}/documents/{strDocId}/revisions/{strDocRevId}/download", records);
        await ProbeAsync("POST /v1/owner/projects/{projectId}/claims/{claimId}/reject", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/claims/{strClaimRejectId}/reject", records,
            new { reason = "Missing breakdown photo" });
        var ownVarRes = await ProbeAsync("POST /v1/owner/projects/{projectId}/variations/scope-change", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/variations/scope-change", records,
            new { title = "Pergola Addition", workItem = "External", description = "Add timber pergola", reason = "Shade", desiredScheduleShiftDays = 3 });
        var ownVarId = TryGetString(ownVarRes.Json, "id") ?? strVarId;
        await ProbeAsync("POST /v1/owner/projects/{projectId}/variations/{variationId}/clarify", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/variations/{ownVarId}/clarify", records,
            new { clarificationNote = "Use treated teak" });
        await ProbeAsync("POST /v1/owner/projects/{projectId}/variations/{variationId}/withdraw", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/variations/{ownVarId}/withdraw", records);
        await ProbeAsync("POST /v1/owner/projects/{projectId}/decisions/{decisionId}/reject", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/decisions/{strDecRejId}/reject", records,
            new { reason = "Provide matte palette" });
        await ProbeAsync("POST /v1/owner/projects/{projectId}/decisions/{decisionId}/material-decision", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/decisions/{strDecStdId}/material-decision", records,
            new { approved = true, notes = "BS4449 confirmed" });
        await ProbeAsync("POST /v1/owner/projects/{projectId}/decisions/{decisionId}/advance-remittance", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/decisions/{strDecStdId}/advance-remittance", records,
            new { referenceNumber = $"ADV-{suffix}", receiptName = "adv.pdf", amountMinorUnits = 250000L });
        await ProbeAsync("POST /v1/owner/projects/{projectId}/chat/translate", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/chat/translate", records,
            new { messageId = strChatMsgId, targetLocale = "ta" });
        await ProbeAsync("POST /v1/owner/projects/{projectId}/chat/formalize", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/chat/formalize", records,
            new { draftText = "please check tile alignment", targetLocale = "en" });
        await ProbeAsync("POST /v1/owner/projects/{projectId}/milestones/{milestoneId}/ai/visual-precheck", HttpMethod.Post, owner,
            $"/v1/owner/projects/{strProjectId}/milestones/{strMsId}/ai/visual-precheck", records, new { publishedOnly = true });
        await ProbeAsync("POST /v1/contractor/projects/{projectId}/milestones/{milestoneId}/ai/visual-precheck", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{strProjectId}/milestones/{strMsId}/ai/visual-precheck", records, new { publishedOnly = false });
        await ProbeAsync("POST /v1/projects/{projectId}/milestones/{milestoneId}/ai/visual-precheck", HttpMethod.Post, owner,
            $"/v1/projects/{strProjectId}/milestones/{strMsId}/ai/visual-precheck", records, new { publishedOnly = true });
        await ProbeAsync("GET /v1/owner/projects/{projectId}/handover", HttpMethod.Get, owner, $"/v1/owner/projects/{strProjectId}/handover", records);
        await ProbeAsync("GET /v1/owner/projects/{projectId}/handover/events", HttpMethod.Get, owner, $"/v1/owner/projects/{strProjectId}/handover/events", records);
        // Seed a fresh unaccepted handover on a 2nd string project for /handover/return-rectification while keeping strProjectId accepted for review
        var strHndRetProj = $"prj_hret_{suffix}";
        using (var scHnd = factory.Services.CreateScope())
        {
            var dbh = scHnd.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            dbh.Projects.Add(new Project
            {
                Id = strHndRetProj, OwnerUserId = ownerId, AwardedContractorOrgId = orgId,
                Title = $"Hnd Return {suffix}", ProjectCode = $"HR-{suffix.ToUpperInvariant()}", ProjectType = "Residential",
                Location = "Kandy", District = "Kandy", Status = "ACTIVE", CreatedAt = now, UpdatedAt = now
            });
            dbh.Set<BuildZync.Domain.Modules.Commercial.DigitalHandover>().Add(new BuildZync.Domain.Modules.Commercial.DigitalHandover
            {
                Id = $"hnd_ret_{suffix}", ProjectId = strHndRetProj, Status = "SubmittedToOwner",
                HandedOverByPmUserId = pmId, SubmittedAt = now, CreatedAt = now
            });
            await dbh.SaveChangesAsync();
        }
        await ProbeAsync("POST /v1/owner/projects/{projectId}/handover/return-rectification", HttpMethod.Post, owner,
            $"/v1/owner/projects/{strHndRetProj}/handover/return-rectification", records, new { returnReason = "Attach terrace warranty" });
        await ProbeAsync("POST /v1/owner/projects/{projectId}/reviews", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/reviews", records,
            new { overallRating = 5, punctualityRating = 5, qualityRating = 5, budgetRating = 4, comment = "Excellent structured delivery." });
        await ProbeAsync("GET /v1/owner/projects/{projectId}/reviews", HttpMethod.Get, owner, $"/v1/owner/projects/{strProjectId}/reviews", records);

        // Contractor Operations (prj_...)
        await ProbeAsync("GET /v1/contractor/dashboard", HttpMethod.Get, pm, "/v1/contractor/dashboard", records);
        await ProbeAsync("GET /v1/contractor/projects", HttpMethod.Get, pm, "/v1/contractor/projects", records);
        await ProbeAsync("GET /v1/contractor/projects/{projectId}", HttpMethod.Get, pm, $"/v1/contractor/projects/{strProjectId}", records);
        await ProbeAsync("GET /v1/contractor/clients/kpis", HttpMethod.Get, pm, "/v1/contractor/clients/kpis", records);
        await ProbeAsync("GET /v1/contractor/clients", HttpMethod.Get, pm, "/v1/contractor/clients", records);
        await ProbeAsync("GET /v1/contractor/clients/{clientKey}", HttpMethod.Get, pm, $"/v1/contractor/clients/{ownerId}", records);
        await ProbeAsync("GET /v1/contractor/clients/{clientKey}/finance", HttpMethod.Get, pm, $"/v1/contractor/clients/{ownerId}/finance", records);
        await ProbeAsync("GET /v1/contractor/staff", HttpMethod.Get, pm, "/v1/contractor/staff", records);
        var opsInvRes = await ProbeAsync("POST /v1/contractor/staff/invitations", HttpMethod.Post, pm, "/v1/contractor/staff/invitations", records,
            new { fullName = "Ops Staff", email = $"ops-staff-{suffix}@buildzync.test", role = "SiteSupervisor", assignedProjectIds = new[] { strProjectId } });
        var opsInvId = TryGetString(opsInvRes.Json, "supervisor", "id") ?? "sinv_missing";
        await ProbeAsync("POST /v1/contractor/staff/invitations/{invitationId}/resend", HttpMethod.Post, pm, $"/v1/contractor/staff/invitations/{opsInvId}/resend", records);
        await ProbeAsync("POST /v1/contractor/staff/assignments/{assignmentId}/revoke", HttpMethod.Post, pm, $"/v1/contractor/staff/assignments/sa_g_{suffix}/revoke", records,
            new { reason = "Reassigned to new site" });

        // Re-grant assignment so GUID tests have active assignment on guidProjectDbId!
        using (var resScope = factory.Services.CreateScope())
        {
            var rdb = resScope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var sa = await rdb.Set<StaffAssignment>().FirstOrDefaultAsync(x => x.Id == $"sa_g_{suffix}");
            if (sa is not null) { sa.IsActive = true; sa.RevokedAt = null; await rdb.SaveChangesAsync(); }
        }

        await ProbeAsync("GET /v1/contractor/projects/{projectId}/finance", HttpMethod.Get, pm, $"/v1/contractor/projects/{strProjectId}/finance", records);
        await ProbeAsync("POST /v1/contractor/projects/{projectId}/claims", HttpMethod.Post, pm, $"/v1/contractor/projects/{strProjectId}/claims", records,
            new { title = "Ops Claim", claimType = "MilestoneProgress", milestoneId = strMsId, baseAmountLkr = 10000L, variationAmountLkr = 0L });
        await ProbeAsync("POST /v1/contractor/projects/{projectId}/expenses", HttpMethod.Post, pm, $"/v1/contractor/projects/{strProjectId}/expenses", records,
            new { category = "Materials", description = "Cement", amountLkr = 25000L, paymentMode = "Cash", paidTo = "Hardware Ltd", expenseDate = DateOnly.FromDateTime(now.UtcDateTime).ToString("yyyy-MM-dd") });
        await ProbeAsync("POST /v1/contractor/payments/{paymentId}/verify", HttpMethod.Post, pm, $"/v1/contractor/payments/{payOpsId}/verify", records,
            new { amountAcknowledgedLkr = 5000L });
        var payOpsDisputeRes = await ProbeAsync("POST /v1/owner/projects/{projectId}/payments", HttpMethod.Post, owner, $"/v1/owner/projects/{strProjectId}/payments", records,
            new { claimId = strClaimId, paymentRef = $"REF-DSP-{suffix}", paymentMethod = "BankTransfer", bankName = "BOC", amountPaidMinorUnits = 200000L, paymentDate = DateOnly.FromDateTime(now.UtcDateTime).ToString("yyyy-MM-dd") });
        var payDisputeId = TryGetString(payOpsDisputeRes.Json, "id") ?? payOpsId;
        await ProbeAsync("POST /v1/contractor/payments/{paymentId}/dispute", HttpMethod.Post, pm, $"/v1/contractor/payments/{payDisputeId}/dispute", records,
            new { disputeNotes = "Short bank credit amount" });

        await ProbeAsync("GET /v1/contractor/projects/{projectId}/variations", HttpMethod.Get, pm, $"/v1/contractor/projects/{strProjectId}/variations", records);
        await ProbeAsync("POST /v1/contractor/projects/{projectId}/variations", HttpMethod.Post, pm, $"/v1/contractor/projects/{strProjectId}/variations", records,
            new { title = "Ops Var", description = "Extra window", costImpactLkr = 5000L, timeImpactDays = 1 });
        await ProbeAsync("POST /v1/contractor/projects/{projectId}/variations/{variationId}/pm-apply-baseline", HttpMethod.Post, pm, $"/v1/contractor/projects/{strProjectId}/variations/{strVarId}/pm-apply-baseline", records, new { });
        var varDraft1Res = await ProbeAsync("POST /v1/contractor/projects/{projectId}/variations", HttpMethod.Post, pm, $"/v1/contractor/projects/{strProjectId}/variations", records,
            new { title = "Ops Draft Var 1", description = "Extra railing", costImpactLkr = 4000L, scheduleDays = 1, isDraft = true });
        var varDraft1Id = TryGetString(varDraft1Res.Json, "id") ?? strVarId;
        await ProbeAsync("PATCH /v1/contractor/projects/{projectId}/variations/{variationId}", HttpMethod.Patch, pm, $"/v1/contractor/projects/{strProjectId}/variations/{varDraft1Id}", records,
            new { title = "Ops Draft Var 1 Updated", costImpactLkr = 4500L, scheduleDays = 2, justification = "Revised drawing" });
        await ProbeAsync("POST /v1/contractor/projects/{projectId}/variations/{variationId}/pm-submit", HttpMethod.Post, pm, $"/v1/contractor/projects/{strProjectId}/variations/{varDraft1Id}/pm-submit", records, new { });
        await ProbeAsync("POST /v1/contractor/projects/{projectId}/variations/{variationId}/pm-withdraw", HttpMethod.Post, pm, $"/v1/contractor/projects/{strProjectId}/variations/{varDraft1Id}/pm-withdraw", records, new { reason = "Scope dropped" });
        var varDraft2Res = await ProbeAsync("POST /v1/contractor/projects/{projectId}/variations", HttpMethod.Post, pm, $"/v1/contractor/projects/{strProjectId}/variations", records,
            new { title = "Ops Draft Var 2", description = "Temp draft", costImpactLkr = 2000L, scheduleDays = 1, isDraft = true });
        var varDraft2Id = TryGetString(varDraft2Res.Json, "id") ?? strVarId;
        await ProbeAsync("DELETE /v1/contractor/projects/{projectId}/variations/{variationId}", HttpMethod.Delete, pm, $"/v1/contractor/projects/{strProjectId}/variations/{varDraft2Id}", records);

        // WBS & Documents & Procurement & Handover (Contractor Active Execution)
        var opsMsRes = await ProbeAsync("POST /v1/contractor/projects/{projectId}/milestones", HttpMethod.Post, pm, $"/v1/contractor/projects/{strProjectId}/milestones", records,
            new { title = "Ops Finish Stage", phaseName = "Finishing" });
        var opsMsId = TryGetString(opsMsRes.Json, "id") ?? strMsId;
        var opsTask1Res = await ProbeAsync("POST /v1/contractor/projects/{projectId}/tasks", HttpMethod.Post, pm, $"/v1/contractor/projects/{strProjectId}/tasks", records,
            new { milestoneId = opsMsId, title = "Ops Floor Tiling", assignedSupervisorId = supId, assigneeName = "Sweep Supervisor" });
        var opsTask1Id = TryGetString(opsTask1Res.Json, "id") ?? strTaskId;
        var opsTask2Res = await ProbeAsync("POST /v1/contractor/projects/{projectId}/tasks", HttpMethod.Post, pm, $"/v1/contractor/projects/{strProjectId}/tasks", records,
            new { milestoneId = opsMsId, title = "Ops Ceiling Painting", assignedSupervisorId = supId, assigneeName = "Sweep Supervisor" });
        var opsTask2Id = TryGetString(opsTask2Res.Json, "id") ?? strTaskId;
        await ProbeAsync("POST /v1/contractor/projects/{projectId}/wbs/tasks/{taskId}/return", HttpMethod.Post, pm, $"/v1/contractor/projects/{strProjectId}/wbs/tasks/{opsTask2Id}/return", records,
            new { reason = "Check edge paint" });
        await ProbeAsync("POST /v1/contractor/projects/{projectId}/wbs/tasks/{taskId}/publish", HttpMethod.Post, pm, $"/v1/contractor/projects/{strProjectId}/wbs/tasks/{opsTask2Id}/publish", records, new { });
        await ProbeAsync("POST /v1/contractor/projects/{projectId}/wbs/tasks/{taskId}/rectify", HttpMethod.Post, pm, $"/v1/contractor/projects/{strProjectId}/wbs/tasks/{opsTask2Id}/rectify", records,
            new { title = "Re-coat ceiling corner", instructionText = "Apply second coat" });

        await ProbeAsync("GET /v1/contractor/projects/{projectId}/documents", HttpMethod.Get, pm, $"/v1/contractor/projects/{strProjectId}/documents", records);
        var opsDocUploadRes = await ProbeAsync("POST /v1/contractor/projects/{projectId}/documents/upload", HttpMethod.Post, pm, $"/v1/contractor/projects/{strProjectId}/documents/upload", records,
            new { title = "Ops Structural Spec", category = "Structural", revision = "v1.0", fileName = "ops-spec.pdf", requiresAcknowledgement = false, publishImmediately = false });
        var opsDocId = TryGetString(opsDocUploadRes.Json, "documentId") ?? strDocId;
        var opsDocRevId = strDocRevId;
        if (opsDocUploadRes.Json.HasValue && opsDocUploadRes.Json.Value.TryGetProperty("items", out var docItemsEl))
        {
            foreach (var docItem in docItemsEl.EnumerateArray())
            {
                if (docItem.TryGetProperty("id", out var dIdEl) && dIdEl.GetString() == opsDocId &&
                    docItem.TryGetProperty("revisions", out var revsEl) && revsEl.GetArrayLength() > 0 &&
                    revsEl[0].TryGetProperty("id", out var rIdEl) && !string.IsNullOrWhiteSpace(rIdEl.GetString()))
                {
                    opsDocRevId = rIdEl.GetString()!;
                    break;
                }
            }
        }
        await ProbeAsync("POST /v1/contractor/projects/{projectId}/documents/{docId}/revisions/{revId}/tech-check", HttpMethod.Post, pm, $"/v1/contractor/projects/{strProjectId}/documents/{opsDocId}/revisions/{opsDocRevId}/tech-check", records,
            new { outcome = "Approved" });
        await ProbeAsync("POST /v1/contractor/projects/{projectId}/documents/{docId}/revisions/{revId}/publish", HttpMethod.Post, pm, $"/v1/contractor/projects/{strProjectId}/documents/{opsDocId}/revisions/{opsDocRevId}/publish", records, new { });
        await ProbeAsync("POST /v1/contractor/projects/{projectId}/documents/{docId}/notes", HttpMethod.Post, pm, $"/v1/contractor/projects/{strProjectId}/documents/{opsDocId}/notes", records,
            new { text = "Approved for site rebar layout", revision = "v1.0" });
        await ProbeAsync("POST /v1/contractor/projects/{projectId}/documents/{docId}/revisions/{revId}/withdraw", HttpMethod.Post, pm, $"/v1/contractor/projects/{strProjectId}/documents/{opsDocId}/revisions/{opsDocRevId}/withdraw", records,
            new { reason = "Replaced by new spec" });

        await ProbeAsync("GET /v1/contractor/projects/{projectId}/procurement", HttpMethod.Get, pm, $"/v1/contractor/projects/{strProjectId}/procurement", records);
        var opsPrReqRes = await ProbeAsync("POST /v1/contractor/projects/{projectId}/procurement/requests", HttpMethod.Post, sup, $"/v1/contractor/projects/{strProjectId}/procurement/requests", records,
            new { materialName = "Reinforcement Steel", unit = "Tons", requestedQty = 5m, needByDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(5)).ToString("yyyy-MM-dd") });
        var opsPrReqId = TryGetString(opsPrReqRes.Json, "id");
        var opsPrPoRes = await ProbeAsync("POST /v1/contractor/projects/{projectId}/procurement/purchase-orders", HttpMethod.Post, pm, $"/v1/contractor/projects/{strProjectId}/procurement/purchase-orders", records,
            new { materialRequestId = opsPrReqId, vendorId = "ven_auto", vendorName = "Ceylon Steel Ltd", materialName = "Reinforcement Steel", unit = "Tons", orderedQty = 5m, unitPriceLkr = 280000m });
        var opsPrPoId = TryGetString(opsPrPoRes.Json, "id") ?? "po_missing";
        var opsPrGrnRes = await ProbeAsync("POST /v1/contractor/projects/{projectId}/procurement/receipts", HttpMethod.Post, sup, $"/v1/contractor/projects/{strProjectId}/procurement/receipts", records,
            new { poId = opsPrPoId, deliveryNoteNo = $"DN-OPS-{suffix}", acceptedQty = 4m, damagedQty = 1m, rejectedQty = 0m, photoUrls = new[] { "https://cdn.buildzync.test/grn.jpg" }, notes = "1 damaged bundle" });
        var opsPrGrnId = TryGetString(opsPrGrnRes.Json, "id") ?? "grn_missing";
        await ProbeAsync("POST /v1/contractor/projects/{projectId}/procurement/receipts/{receiptId}/resolve", HttpMethod.Post, pm, $"/v1/contractor/projects/{strProjectId}/procurement/receipts/{opsPrGrnId}/resolve", records,
            new { resolutionNotes = "Supplier credit note accepted" });

        await ProbeAsync("GET /v1/contractor/projects/{projectId}/handover", HttpMethod.Get, pm, $"/v1/contractor/projects/{strProjectId}/handover", records);
        await ProbeAsync("POST /v1/contractor/projects/{projectId}/handover/package", HttpMethod.Post, pm, $"/v1/contractor/projects/{strProjectId}/handover/package", records,
            new { action = "addChecklistItem", title = "Electrical Single Line Diagram", category = "AsBuilt", isRequired = true });
        await ProbeAsync("GET /v1/contractor/projects/{projectId}/chat", HttpMethod.Get, pm, $"/v1/contractor/projects/{strProjectId}/chat", records);
        await ProbeAsync("POST /v1/contractor/projects/{projectId}/chat/messages", HttpMethod.Post, pm, $"/v1/contractor/projects/{strProjectId}/chat/messages", records,
            new { bodyText = "Contractor reply" });
        await ProbeAsync("GET /v1/contractor/notifications", HttpMethod.Get, pm, "/v1/contractor/notifications", records);
        await ProbeAsync("POST /v1/contractor/notifications/{notificationId}/read", HttpMethod.Post, pm, $"/v1/contractor/notifications/{strPmNotifId}/read", records);
        await ProbeAsync("POST /v1/contractor/notifications/read-all", HttpMethod.Post, pm, "/v1/contractor/notifications/read-all", records);
        await ProbeAsync("GET /v1/contractor/reports/audit-logs", HttpMethod.Get, pm, "/v1/contractor/reports/audit-logs", records);

        // Supervisor Operations (prj_...)
        var opsDate = DateOnly.FromDateTime(now.UtcDateTime).ToString("yyyy-MM-dd");
        await ProbeAsync("GET /v1/supervisor/projects/{projectId}/operations", HttpMethod.Get, sup, $"/v1/supervisor/projects/{strProjectId}/operations", records);
        var opsWorkerRes = await ProbeAsync("POST /v1/supervisor/projects/{projectId}/workers", HttpMethod.Post, sup, $"/v1/supervisor/projects/{strProjectId}/workers", records,
            new { fullName = "Ops Mason", trade = "Mason", phone = "+94775551111" });
        var opsWorkerId = TryGetString(opsWorkerRes.Json, "id") ?? "wf_missing";
        await ProbeAsync("POST /v1/supervisor/projects/{projectId}/attendance", HttpMethod.Post, sup, $"/v1/supervisor/projects/{strProjectId}/attendance", records,
            new { workerId = opsWorkerId, date = opsDate, status = "Present" });
        await ProbeAsync("POST /v1/supervisor/projects/{projectId}/attendance/mark-all", HttpMethod.Post, sup, $"/v1/supervisor/projects/{strProjectId}/attendance/mark-all", records,
            new { date = opsDate, auditNote = "Morning roll call" });
        await ProbeAsync("POST /v1/supervisor/projects/{projectId}/attendance/muster-photo", HttpMethod.Post, sup, $"/v1/supervisor/projects/{strProjectId}/attendance/muster-photo", records,
            new { date = opsDate, photoUrl = "https://cdn.buildzync.test/muster.jpg", fileName = "muster.jpg", notes = "Full squad lineup" });
        await ProbeAsync("POST /v1/supervisor/projects/{projectId}/attendance/muster-photo/verify", HttpMethod.Post, pm, $"/v1/supervisor/projects/{strProjectId}/attendance/muster-photo/verify", records,
            new { date = opsDate, approve = true, pmNotes = "Confirmed headcount" });
        await ProbeAsync("POST /v1/supervisor/projects/{projectId}/daily-reports", HttpMethod.Post, sup, $"/v1/supervisor/projects/{strProjectId}/daily-reports", records,
            new { reportDate = opsDate, weatherCondition = "SunnyClear", summaryOfWork = "Blockwork completed", labourHeadcount = 6 });
        var drLogRes = await ProbeAsync("POST /v1/supervisor/projects/{projectId}/daily-reports/submit-log", HttpMethod.Post, sup, $"/v1/supervisor/projects/{strProjectId}/daily-reports/submit-log", records,
            new { reportDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(-1)).ToString("yyyy-MM-dd"), weatherCondition = "Clear", summaryOfWork = "Curing & formwork check", labourHeadcount = 7, photos = new[] { "https://cdn.buildzync.test/dr1.jpg" } });
        var drLogId = TryGetString(drLogRes.Json, "id") ?? "rep_missing";
        await ProbeAsync("POST /v1/supervisor/projects/{projectId}/daily-reports/{reportId}/pm-review", HttpMethod.Post, pm, $"/v1/supervisor/projects/{strProjectId}/daily-reports/{drLogId}/pm-review", records,
            new { notes = "Reviewed daily progress" });
        await ProbeAsync("POST /v1/supervisor/projects/{projectId}/daily-reports/{reportId}/pm-return", HttpMethod.Post, pm, $"/v1/supervisor/projects/{strProjectId}/daily-reports/{drLogId}/pm-return", records,
            new { reason = "Clarify afternoon weather" });
        await ProbeAsync("POST /v1/supervisor/projects/{projectId}/daily-reports/submit-log", HttpMethod.Post, sup, $"/v1/supervisor/projects/{strProjectId}/daily-reports/submit-log", records,
            new { reportDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(-1)).ToString("yyyy-MM-dd"), weatherCondition = "Cloudy", summaryOfWork = "Clarified weather & curing completed", labourHeadcount = 7, photos = new[] { "https://cdn.buildzync.test/dr2.jpg" } });
        await ProbeAsync("POST /v1/supervisor/projects/{projectId}/daily-reports/{reportId}/pm-publish", HttpMethod.Post, pm, $"/v1/supervisor/projects/{strProjectId}/daily-reports/{drLogId}/pm-publish", records, new { });

        await ProbeAsync("POST /v1/supervisor/projects/{projectId}/tasks/{taskId}/acknowledge", HttpMethod.Post, sup, $"/v1/supervisor/projects/{strProjectId}/tasks/{opsTask1Id}/acknowledge", records, new { });
        await ProbeAsync("POST /v1/supervisor/projects/{projectId}/tasks/{taskId}/blocker", HttpMethod.Post, sup, $"/v1/supervisor/projects/{strProjectId}/tasks/{opsTask1Id}/blocker", records,
            new { category = "Material Delay", reason = "Awaiting tile adhesive" });
        await ProbeAsync("POST /v1/supervisor/projects/{projectId}/tasks/{taskId}/resolve-blocker", HttpMethod.Post, sup, $"/v1/supervisor/projects/{strProjectId}/tasks/{opsTask1Id}/resolve-blocker", records, new { });
        await ProbeAsync("POST /v1/supervisor/projects/{projectId}/tasks/{taskId}/submit-completion", HttpMethod.Post, sup, $"/v1/supervisor/projects/{strProjectId}/tasks/{opsTask1Id}/submit-completion", records,
            new { photos = new[] { "https://cdn.buildzync.test/tile1.jpg" }, notes = "Tiles laid" });
        await ProbeAsync("POST /v1/supervisor/projects/{projectId}/tasks/{taskId}/pm-return", HttpMethod.Post, pm, $"/v1/supervisor/projects/{strProjectId}/tasks/{opsTask1Id}/pm-return", records,
            new { reason = "Re-grout skirting" });
        await ProbeAsync("POST /v1/supervisor/projects/{projectId}/tasks/{taskId}/submit-completion", HttpMethod.Post, sup, $"/v1/supervisor/projects/{strProjectId}/tasks/{opsTask1Id}/submit-completion", records,
            new { photos = new[] { "https://cdn.buildzync.test/tile2.jpg" }, notes = "Skirting grouted" });
        await ProbeAsync("POST /v1/supervisor/projects/{projectId}/tasks/{taskId}/pm-publish", HttpMethod.Post, pm, $"/v1/supervisor/projects/{strProjectId}/tasks/{opsTask1Id}/pm-publish", records, new { });

        // =========================================================================
        // 6. ALL ACTIVE PROJECT GUID MODULES ({projectId:guid})
        // =========================================================================
        await ProbeAsync("GET /v1/active/projects/{projectId:guid}", HttpMethod.Get, owner, $"/v1/active/projects/{projGuid}", records);
        await ProbeAsync("GET /v1/active/projects/{projectId:guid}/planning", HttpMethod.Get, owner, $"/v1/active/projects/{projGuid}/planning", records);
        await ProbeAsync("GET /v1/active/projects/{projectId:guid}/field-operations", HttpMethod.Get, owner, $"/v1/active/projects/{projGuid}/field-operations", records);
        await ProbeAsync("GET /v1/active/projects/{projectId:guid}/procurement", HttpMethod.Get, owner, $"/v1/active/projects/{projGuid}/procurement", records);
        await ProbeAsync("GET /v1/active/projects/{projectId:guid}/documents", HttpMethod.Get, owner, $"/v1/active/projects/{projGuid}/documents", records);
        await ProbeAsync("GET /v1/active/projects/{projectId:guid}/finance", HttpMethod.Get, owner, $"/v1/active/projects/{projGuid}/finance", records);
        await ProbeAsync("GET /v1/active/projects/{projectId:guid}/variations", HttpMethod.Get, owner, $"/v1/active/projects/{projGuid}/variations", records);
        await ProbeAsync("GET /v1/active/projects/{projectId:guid}/handover", HttpMethod.Get, owner, $"/v1/active/projects/{projGuid}/handover", records);
        await ProbeAsync("GET /v1/active/projects/{projectId:guid}/communications", HttpMethod.Get, owner, $"/v1/active/projects/{projGuid}/communications", records);

        // Planning & Task Execution
        await ProbeAsync("GET /v1/projects/{projectId:guid}/milestones", HttpMethod.Get, pm, $"/v1/projects/{projGuid}/milestones", records);
        await ProbeAsync("GET /v1/projects/{projectId:guid}/milestones/{milestoneId:guid}/execution", HttpMethod.Get, pm, $"/v1/projects/{projGuid}/milestones/{msGuid}/execution", records);
        await ProbeAsync("GET /v1/projects/{projectId:guid}/milestones/{milestoneId:guid}/tasks", HttpMethod.Get, pm, $"/v1/projects/{projGuid}/milestones/{msGuid}/tasks", records);
        await ProbeAsync("GET /v1/projects/{projectId:guid}/milestones/{milestoneId:guid}/tasks/{taskId:guid}", HttpMethod.Get, pm, $"/v1/projects/{projGuid}/milestones/{msGuid}/tasks/{task1Guid}", records);
        await ProbeAsync("GET /v1/projects/{projectId:guid}/tasks/{taskId:guid}/execution", HttpMethod.Get, pm, $"/v1/projects/{projGuid}/tasks/{task1Guid}/execution", records);
        await ProbeAsync("GET /v1/projects/{projectId:guid}/tasks/{taskId:guid}/quality-issue", HttpMethod.Get, pm, $"/v1/projects/{projGuid}/tasks/{task2Guid}/quality-issue", records);

        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/tasks/{taskId:guid}/assign", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/tasks/{task4Guid}/assign", records,
            new TaskAssignRequest(supGuid, 1));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/tasks/{taskId:guid}/unassign", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/tasks/{task4Guid}/unassign", records,
            new TaskUnassignRequest(2));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/tasks/{taskId:guid}/assign", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/tasks/{task1Guid}/assign", records,
            new TaskAssignRequest(supGuid, 1));
        await ProbeAsync("POST /v1/supervisor/projects/{projectId:guid}/tasks/{taskId:guid}/start", HttpMethod.Post, sup, $"/v1/supervisor/projects/{projGuid}/tasks/{task1Guid}/start", records,
            new TaskStartRequest(2));
        await ProbeAsync("POST /v1/supervisor/projects/{projectId:guid}/tasks/{taskId:guid}/progress", HttpMethod.Post, sup, $"/v1/supervisor/projects/{projGuid}/tasks/{task1Guid}/progress", records,
            new TaskProgressRequest(50, 3));
        await ProbeAsync("PATCH /v1/supervisor/projects/{projectId:guid}/tasks/{taskId:guid}", HttpMethod.Patch, sup, $"/v1/supervisor/projects/{projGuid}/tasks/{task1Guid}", records,
            new TaskProgressRequest(95, 4));

        // Evidence Media Upload Session -> Retry -> Complete -> DownloadGrant -> Task Complete -> Quality flow
        var up1Res = await ProbeAsync("POST /v1/files/upload-sessions", HttpMethod.Post, sup, $"/v1/files/upload-sessions?projectId={projGuid}", records,
            new MediaUploadSessionRequest(task1Guid, "image/jpeg", 2048L));
        var int1Guid = TryGetGuid(up1Res.Json, "intentId") ?? Guid.NewGuid();
        await ProbeAsync("POST /v1/files/upload-sessions/{intentId:guid}/retry", HttpMethod.Post, sup, $"/v1/files/upload-sessions/{int1Guid}/retry", records);
        var shaHex = new string('a', 64);
        var comp1Res = await ProbeAsync("POST /v1/files/{assetId:guid}/complete", HttpMethod.Post, sup, $"/v1/files/{Guid.NewGuid()}/complete", records,
            new MediaCompleteUploadRequest(int1Guid, $"projects/{projGuid}/tasks/{task1Guid}/done.jpg", shaHex, "OwnerPublished"));
        var asset1Guid = TryGetGuid(comp1Res.Json, "fileAssetId") ?? TryGetGuid(comp1Res.Json, "assetId") ?? Guid.NewGuid();
        await ProbeAsync("POST /v1/files/{assetId:guid}/download-grants", HttpMethod.Post, owner, $"/v1/files/{asset1Guid}/download-grants", records);

        // Option 2 Presigned R2 / LocalDev Storage Flow Probes (/v1/files/storage-status, presign-upload, dev-upload, complete, download-url, dev-download)
        await ProbeAsync("GET /v1/files/storage-status", HttpMethod.Get, pm, "/v1/files/storage-status", records);
        var presignPdfRes = await ProbeAsync("POST /v1/files/presign-upload", HttpMethod.Post, pm, "/v1/files/presign-upload", records,
            new { fileName = "sweep-slab.pdf", mimeType = "application/pdf", sizeBytes = 32L, category = "Structural", projectId = strProjectId, accessClass = "OwnerShared" });
        var presignedAssetId = TryGetString(presignPdfRes.Json, "fileAssetId") ?? "ast_missing";
        var devPutPath = TryGetString(presignPdfRes.Json, "uploadUrl") ?? $"/v1/files/dev-upload/{presignedAssetId}";
        using (var rawPdfReq = new HttpRequestMessage(HttpMethod.Put, devPutPath))
        {
            rawPdfReq.Content = new ByteArrayContent("%PDF-1.4\n1 0 obj<<>>endobj\n%%EOF"u8.ToArray());
            rawPdfReq.Content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            using var rawPdfResp = await pm.SendAsync(rawPdfReq);
            records.Add(new ProbeRecord("PUT", "/v1/files/dev-upload/{fileAssetId}", devPutPath, (int)rawPdfResp.StatusCode, await rawPdfResp.Content.ReadAsStringAsync()));
        }
        await ProbeAsync("POST /v1/files/uploads/{fileAssetId}/complete", HttpMethod.Post, pm, $"/v1/files/uploads/{presignedAssetId}/complete", records, new { });
        var dlUrlRes = await ProbeAsync("GET /v1/files/{fileAssetId}/download-url", HttpMethod.Get, owner, $"/v1/files/{presignedAssetId}/download-url", records);
        var devGetPath = TryGetString(dlUrlRes.Json, "downloadUrl") ?? $"/v1/files/dev-download/{presignedAssetId}";
        await ProbeAsync("GET /v1/files/dev-download/{fileAssetId}", HttpMethod.Get, owner, devGetPath, records);

        await ProbeAsync("POST /v1/supervisor/projects/{projectId:guid}/tasks/{taskId:guid}/complete", HttpMethod.Post, sup, $"/v1/supervisor/projects/{projGuid}/tasks/{task1Guid}/complete", records,
            new TaskCompleteRequest(int1Guid, asset1Guid, 5));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/tasks/{taskId:guid}/publish", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/tasks/{task1Guid}/publish", records);
        await ProbeAsync("POST /v1/owner/projects/{projectId:guid}/milestones/{milestoneId:guid}/tasks/{taskId:guid}/accept", HttpMethod.Post, owner,
            $"/v1/owner/projects/{projGuid}/milestones/{msGuid}/tasks/{task1Guid}/accept", records, new TaskAcceptRequest());

        // Defect Flag -> Owner Inspection Evidence -> Assign Rectification -> Complete Rectification Task -> Rectify -> Rectification Evidence -> Republish -> Reopen -> Accept -> Milestone Accept
        await ProbeAsync("POST /v1/owner/projects/{projectId:guid}/milestones/{milestoneId:guid}/tasks/{taskId:guid}/flag-defect", HttpMethod.Post, owner,
            $"/v1/owner/projects/{projGuid}/milestones/{msGuid}/tasks/{task2Guid}/flag-defect", records,
            new TaskDefectFlagRequest("Plaster crack", asset1Guid));
        var rectEvRes = await ProbeAsync("POST /v1/files/upload-sessions", HttpMethod.Post, pm, $"/v1/files/upload-sessions?projectId={projGuid}", records,
            new MediaUploadSessionRequest(taskRectGuid, "image/jpeg", 1024L));
        var rectIntGuid = TryGetGuid(rectEvRes.Json, "intentId") ?? Guid.NewGuid();
        var rectCompRes = await ProbeAsync("POST /v1/files/{assetId:guid}/complete", HttpMethod.Post, pm, $"/v1/files/{Guid.NewGuid()}/complete", records,
            new MediaCompleteUploadRequest(rectIntGuid, $"projects/{projGuid}/tasks/{taskRectGuid}/rect.jpg", shaHex, "OwnerPublished"));
        var rectAssetGuid = TryGetGuid(rectCompRes.Json, "fileAssetId") ?? TryGetGuid(rectCompRes.Json, "assetId") ?? asset1Guid;
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/tasks/{taskId:guid}/assign", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/tasks/{taskRectGuid}/assign", records,
            new TaskAssignRequest(supGuid, 1));
        await ProbeAsync("POST /v1/supervisor/projects/{projectId:guid}/tasks/{taskId:guid}/start", HttpMethod.Post, sup, $"/v1/supervisor/projects/{projGuid}/tasks/{taskRectGuid}/start", records,
            new TaskStartRequest(2));
        var rectTaskCompRes = await ProbeAsync("POST /v1/supervisor/projects/{projectId:guid}/tasks/{taskId:guid}/complete", HttpMethod.Post, sup, $"/v1/supervisor/projects/{projGuid}/tasks/{taskRectGuid}/complete", records,
            new TaskCompleteRequest(rectIntGuid, rectAssetGuid, 3));
        var rectEvGuid = TryGetGuid(rectTaskCompRes.Json, "evidenceId") ?? ev2Guid;

        await ProbeAsync("POST /v1/owner/projects/{projectId:guid}/tasks/{taskId:guid}/quality/evidence/owner-inspection", HttpMethod.Post, owner,
            $"/v1/owner/projects/{projGuid}/tasks/{task2Guid}/quality/evidence/owner-inspection", records, new QualityEvidenceLinkRequest(ev2Guid));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/tasks/{taskId:guid}/assign-rectification", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/tasks/{task2Guid}/assign-rectification", records, new AssignRectificationRequest(taskRectGuid));
        await ProbeAsync("POST /v1/supervisor/projects/{projectId:guid}/tasks/{taskId:guid}/rectify", HttpMethod.Post, sup,
            $"/v1/supervisor/projects/{projGuid}/tasks/{task2Guid}/rectify", records, new TaskRectificationRequest("Crack replastered", rectAssetGuid));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/tasks/{taskId:guid}/quality/evidence/rectification", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/tasks/{task2Guid}/quality/evidence/rectification", records, new QualityEvidenceLinkRequest(rectEvGuid));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/tasks/{taskId:guid}/publish", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/tasks/{task2Guid}/publish", records);
        await ProbeAsync("POST /v1/owner/projects/{projectId:guid}/milestones/{milestoneId:guid}/tasks/{taskId:guid}/reopen", HttpMethod.Post, owner,
            $"/v1/owner/projects/{projGuid}/milestones/{msGuid}/tasks/{task2Guid}/reopen", records, new TaskIssueReopenRequest("Still minor hairline crack"));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/tasks/{taskId:guid}/assign-rectification", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/tasks/{task2Guid}/assign-rectification", records, new AssignRectificationRequest(taskRectGuid));
        await ProbeAsync("POST /v1/supervisor/projects/{projectId:guid}/tasks/{taskId:guid}/rectify", HttpMethod.Post, sup,
            $"/v1/supervisor/projects/{projGuid}/tasks/{task2Guid}/rectify", records, new TaskRectificationRequest("Repainted", rectAssetGuid));
        var t2PubRes = await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/tasks/{taskId:guid}/publish", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/tasks/{task2Guid}/publish", records);
        var t2AccRound = TryGetInt(t2PubRes.Json, "roundNo") ?? 2;
        await ProbeAsync("POST /v1/owner/projects/{projectId:guid}/milestones/{milestoneId:guid}/tasks/{taskId:guid}/accept", HttpMethod.Post, owner,
            $"/v1/owner/projects/{projGuid}/milestones/{msGuid}/tasks/{task2Guid}/accept", records, new TaskAcceptRequest(t2AccRound));
        await ProbeAsync("POST /v1/owner/projects/{projectId:guid}/milestones/{milestoneId:guid}/accept", HttpMethod.Post, owner,
            $"/v1/owner/projects/{projGuid}/milestones/{msGuid}/accept", records, new MilestoneAcceptRequest(1));

        // Daily Reports Full State Machine
        var drDate1 = DateOnly.FromDateTime(now.UtcDateTime.AddDays(-2));
        var drDate2 = DateOnly.FromDateTime(now.UtcDateTime.AddDays(-1));
        var dr1Res = await ProbeAsync("POST /v1/supervisor/projects/{projectId:guid}/daily-reports/drafts", HttpMethod.Post, sup,
            $"/v1/supervisor/projects/{projGuid}/daily-reports/drafts", records, new DailyReportDraftRequest(drDate1, "SunnyClear"));
        var dr1Id = TryGetGuid(dr1Res.Json, "reportId") ?? Guid.NewGuid();
        await ProbeAsync("PATCH /v1/supervisor/projects/{projectId:guid}/daily-reports/{reportId:guid}", HttpMethod.Patch, sup,
            $"/v1/supervisor/projects/{projGuid}/daily-reports/{dr1Id}", records, new DailyReportUpdateRequest("Curing completed", 8));
        var dr1Sub = await ProbeAsync("POST /v1/supervisor/projects/{projectId:guid}/daily-reports/{reportId:guid}/submit", HttpMethod.Post, sup,
            $"/v1/supervisor/projects/{projGuid}/daily-reports/{dr1Id}/submit", records);
        var dr1Rev = await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/daily-reports/{reportId:guid}/begin-review", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/daily-reports/{dr1Id}/begin-review", records, new DailyReportVersionedRequest(1));
        var dr1RetRv = dr1Rev.Json is { ValueKind: JsonValueKind.Object } jo1 && jo1.TryGetProperty("rowVersion", out var p1) && p1.TryGetInt64(out var v1rv) ? v1rv : 2;
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/daily-reports/{reportId:guid}/return", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/daily-reports/{dr1Id}/return", records, new DailyReportReturnRequest(dr1RetRv, "Add cement bags"));
        await ProbeAsync("POST /v1/supervisor/projects/{projectId:guid}/daily-reports/{reportId:guid}/open-correction", HttpMethod.Post, sup,
            $"/v1/supervisor/projects/{projGuid}/daily-reports/{dr1Id}/open-correction", records);
        await ProbeAsync("POST /v1/supervisor/projects/{projectId}/ai/daily-log-transcribe", HttpMethod.Post, sup,
            $"/v1/supervisor/projects/{projGuid}/ai/daily-log-transcribe", records,
            new { voiceTranscript = "இன்று காலை 8:00 மணிக்கு தூண்கள் C1 முதல் C8 வரை கான்கிரீட் போடப்பட்டது. 14 பேர் வேலை செய்தனர்.", inputLocale = "ta", consentRecorded = true });
        await ProbeAsync("POST /v1/supervisor/projects/{projectId}/daily-reports/ai/voice-draft", HttpMethod.Post, sup,
            $"/v1/supervisor/projects/{projGuid}/daily-reports/ai/voice-draft", records,
            new { voiceTranscript = "Columns C1 to C8 poured today. 14 workers on site. No rain.", inputLocale = "en", consentRecorded = true });

        var dr2Res = await ProbeAsync("POST /v1/supervisor/projects/{projectId}/daily-reports", HttpMethod.Post, sup,
            $"/v1/supervisor/projects/{projGuid}/daily-reports", records, new DailyReportDraftRequest(drDate2, "SunnyClear"));
        var dr2Id = TryGetGuid(dr2Res.Json, "reportId") ?? dr1Id;
        await ProbeAsync("PATCH /v1/supervisor/projects/{projectId:guid}/daily-reports/{reportId:guid}", HttpMethod.Patch, sup,
            $"/v1/supervisor/projects/{projGuid}/daily-reports/{dr2Id}", records, new DailyReportUpdateRequest("Day 2 curing", 6));
        await ProbeAsync("POST /v1/supervisor/projects/{projectId:guid}/daily-reports/{reportId:guid}/submit", HttpMethod.Post, sup,
            $"/v1/supervisor/projects/{projGuid}/daily-reports/{dr2Id}/submit", records);
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/daily-reports/{reportId:guid}/approve", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/daily-reports/{dr2Id}/approve", records, new DailyReportVersionedRequest(1));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/daily-reports/{reportId:guid}/publish", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/daily-reports/{dr2Id}/publish", records, new DailyReportVersionedRequest(2));
        await ProbeAsync("GET /v1/projects/{projectId:guid}/daily-reports", HttpMethod.Get, owner, $"/v1/projects/{projGuid}/daily-reports", records);
        await ProbeAsync("GET /v1/projects/{projectId:guid}/daily-reports/{reportIdOrDate}", HttpMethod.Get, owner, $"/v1/projects/{projGuid}/daily-reports/{dr2Id}", records);
        await ProbeAsync("GET /v1/projects/{projectId:guid}/daily-reports/{reportIdOrDate}", HttpMethod.Get, owner, $"/v1/projects/{projGuid}/daily-reports/{drDate2:yyyy-MM-dd}", records);
        await ProbeAsync("GET /v1/owner/projects/{projectId:guid}/published-evidence", HttpMethod.Get, owner, $"/v1/owner/projects/{projGuid}/published-evidence", records);

        // Workforce, Attendance & Machinery
        var wfRes = await ProbeAsync("POST /v1/contractor/workforce", HttpMethod.Post, pm, "/v1/contractor/workforce", records,
            new WorkforceRegisterRequest("Kumara Perera", "Mason", 3500_00L));
        var wfGuid = TryGetGuid(wfRes.Json, "workforceMemberId") ?? TryGetGuid(wfRes.Json, "memberId") ?? Guid.NewGuid();
        await ProbeAsync("GET /v1/contractor/workforce", HttpMethod.Get, pm, "/v1/contractor/workforce", records);
        await ProbeAsync("GET /v1/contractor/workforce/{memberId:guid}", HttpMethod.Get, pm, $"/v1/contractor/workforce/{wfGuid}", records);
        await ProbeAsync("PUT /v1/contractor/workforce/{memberId:guid}/labour-rate", HttpMethod.Put, pm, $"/v1/contractor/workforce/{wfGuid}/labour-rate", records,
            new LabourRateUpsertRequest(4200_00L));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/workforce-allocations", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/workforce-allocations", records,
            new WorkforceAllocateRequest(wfGuid, DateOnly.FromDateTime(now.UtcDateTime), "Day", task1Guid));
        await ProbeAsync("GET /v1/contractor/projects/{projectId:guid}/workforce-allocations", HttpMethod.Get, pm, $"/v1/contractor/projects/{projGuid}/workforce-allocations", records);

        await ProbeAsync("POST /v1/supervisor/projects/{projectId:guid}/attendance/check-in", HttpMethod.Post, sup, $"/v1/supervisor/projects/{projGuid}/attendance/check-in", records,
            new AttendanceCheckInRequest(wfGuid, DateOnly.FromDateTime(now.UtcDateTime)));
        await ProbeAsync("POST /v1/supervisor/projects/{projectId:guid}/attendance/muster", HttpMethod.Post, sup, $"/v1/supervisor/projects/{projGuid}/attendance/muster", records,
            new AttendanceMusterRequest(wfGuid, DateOnly.FromDateTime(now.UtcDateTime), "Night", true, 8m));
        await ProbeAsync("GET /v1/supervisor/projects/{projectId:guid}/attendance/today", HttpMethod.Get, sup, $"/v1/supervisor/projects/{projGuid}/attendance/today", records);
        await ProbeAsync("GET /v1/contractor/projects/{projectId:guid}/attendance/muster", HttpMethod.Get, pm, $"/v1/contractor/projects/{projGuid}/attendance/muster", records);
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/attendance/muster/verify", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/attendance/muster/verify", records,
            new AttendanceMusterVerifyRequest(DateOnly.FromDateTime(now.UtcDateTime)));
        await ProbeAsync("GET /v1/contractor/projects/{projectId:guid}/labour-cost-summary", HttpMethod.Get, pm, $"/v1/contractor/projects/{projGuid}/labour-cost-summary", records);

        // Procurement (Vendor -> MR -> PO -> Transition -> GRN -> Exception -> Close -> Machinery)
        var vndRes = await ProbeAsync("POST /v1/contractor/vendors", HttpMethod.Post, pm, "/v1/contractor/vendors", records,
            new ExternalVendorCreateRequest("Lanka Cement Co", "Cement", "Saman", "+94778889999"));
        var vndGuid = TryGetGuid(vndRes.Json, "vendorId") ?? Guid.NewGuid();
        await ProbeAsync("GET /v1/contractor/vendors", HttpMethod.Get, pm, "/v1/contractor/vendors", records);
        await ProbeAsync("GET /v1/contractor/vendors/{vendorId:guid}", HttpMethod.Get, pm, $"/v1/contractor/vendors/{vndGuid}", records);

        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/machinery", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/machinery", records,
            new MachineryRentalRegisterRequest("Concrete Mixer", vndGuid, DateOnly.FromDateTime(now.UtcDateTime), 15000_00L, true));
        await ProbeAsync("GET /v1/contractor/projects/{projectId:guid}/machinery", HttpMethod.Get, pm, $"/v1/contractor/projects/{projGuid}/machinery", records);
        var rentRes = await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/machinery-rentals", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/machinery-rentals", records,
            new MachineryRentalRegisterRequest("Excavator", vndGuid, DateOnly.FromDateTime(now.UtcDateTime), 45000_00L, true));
        var rentGuid = TryGetGuid(rentRes.Json, "rentalId") ?? Guid.NewGuid();
        await ProbeAsync("GET /v1/contractor/projects/{projectId:guid}/machinery-rentals", HttpMethod.Get, pm, $"/v1/contractor/projects/{projGuid}/machinery-rentals", records);
        await ProbeAsync("GET /v1/contractor/projects/{projectId:guid}/machinery-rentals/{rentalId:guid}", HttpMethod.Get, pm, $"/v1/contractor/projects/{projGuid}/machinery-rentals/{rentGuid}", records);
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/machinery-rentals/{rentalId:guid}/demobilise", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/machinery-rentals/{rentGuid}/demobilise", records);

        var mrRes = await ProbeAsync("POST /v1/supervisor/projects/{projectId:guid}/materials/requests", HttpMethod.Post, sup, $"/v1/supervisor/projects/{projGuid}/materials/requests", records,
            new MaterialRequestCreateRequest(task1Guid, "OPC Cement", "50kg bags", "bags", 50m, DateOnly.FromDateTime(now.UtcDateTime.AddDays(3))));
        var mrGuid = TryGetGuid(mrRes.Json, "materialRequestId") ?? Guid.NewGuid();
        await ProbeAsync("GET /v1/projects/{projectId:guid}/materials/requests", HttpMethod.Get, pm, $"/v1/projects/{projGuid}/materials/requests", records);
        await ProbeAsync("GET /v1/projects/{projectId:guid}/materials/requests/{materialRequestId:guid}", HttpMethod.Get, pm, $"/v1/projects/{projGuid}/materials/requests/{mrGuid}", records);
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/materials/requests/{materialRequestId:guid}/review", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/materials/requests/{mrGuid}/review", records,
            new MaterialRequestReviewRequest("ApproveForQuote"));

        var poRes = await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/purchase-orders", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/purchase-orders", records,
            new PurchaseOrderIssueRequest(mrGuid, vndGuid, $"PO-{suffix}", 125000_00L, DateOnly.FromDateTime(now.UtcDateTime.AddDays(4))));
        var poGuid = TryGetGuid(poRes.Json, "purchaseOrderId") ?? Guid.NewGuid();
        await ProbeAsync("GET /v1/contractor/projects/{projectId:guid}/purchase-orders", HttpMethod.Get, pm, $"/v1/contractor/projects/{projGuid}/purchase-orders", records);
        await ProbeAsync("GET /v1/supervisor/projects/{projectId:guid}/purchase-orders", HttpMethod.Get, sup, $"/v1/supervisor/projects/{projGuid}/purchase-orders", records);
        await ProbeAsync("GET /v1/contractor/projects/{projectId:guid}/purchase-orders/{purchaseOrderId:guid}", HttpMethod.Get, pm, $"/v1/contractor/projects/{projGuid}/purchase-orders/{poGuid}", records);
        var supPoRes = await ProbeAsync("GET /v1/supervisor/projects/{projectId:guid}/purchase-orders/{purchaseOrderId:guid}", HttpMethod.Get, sup, $"/v1/supervisor/projects/{projGuid}/purchase-orders/{poGuid}", records);
        var poLineGuid = TryArrayItemGuid(supPoRes.Json, "lines", 0, "purchaseOrderLineId") ?? Guid.NewGuid();
        var grnRes = await ProbeAsync("POST /v1/supervisor/projects/{projectId:guid}/purchase-orders/{purchaseOrderId:guid}/receive-grn", HttpMethod.Post, sup,
            $"/v1/supervisor/projects/{projGuid}/purchase-orders/{poGuid}/receive-grn", records,
            new GoodsReceiptRequest($"GRN-{suffix}", DateOnly.FromDateTime(now.UtcDateTime), "DN-1", "WP-1234",
                [new GoodsReceiptLineRequest(poLineGuid, 50m, 45m, 5m, 0m, "5 torn bags")], "5 torn bags"));
        var grnGuid = TryGetGuid(grnRes.Json, "goodsReceiptId") ?? TryGetGuid(grnRes.Json, "receiptId") ?? Guid.NewGuid();
        await ProbeAsync("GET /v1/contractor/projects/{projectId:guid}/purchase-orders/{purchaseOrderId:guid}/receipts", HttpMethod.Get, pm, $"/v1/contractor/projects/{projGuid}/purchase-orders/{poGuid}/receipts", records);
        await ProbeAsync("GET /v1/projects/{projectId:guid}/materials/receipts", HttpMethod.Get, pm, $"/v1/projects/{projGuid}/materials/receipts", records);
        await ProbeAsync("GET /v1/projects/{projectId:guid}/materials/receipts/{receiptId:guid}", HttpMethod.Get, pm, $"/v1/projects/{projGuid}/materials/receipts/{grnGuid}", records);
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/materials/receipts/{receiptId:guid}/review-exception", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/materials/receipts/{grnGuid}/review-exception", records, new GrnExceptionReviewRequest("Credited supplier invoice"));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/purchase-orders/{purchaseOrderId:guid}/transition", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/purchase-orders/{poGuid}/transition", records, new PurchaseOrderTransitionRequest("Delivered", 2));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/purchase-orders/{purchaseOrderId:guid}/close", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/purchase-orders/{poGuid}/close", records, new PurchaseOrderCloseRequest(3));

        // Variations (all aliases & baseline adjustments)
        var v1Res = await ProbeAsync("POST /v1/contractor/projects/{projectId}/variations", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/variations", records, new VariationCreateRequest($"V1-{suffix}", "Extra Porch", "Add front porch", 300000_00L, 5));
        var v1Guid = TryGetGuid(v1Res.Json, "variationId") ?? Guid.NewGuid();
        await ProbeAsync("GET /v1/projects/{projectId:guid}/variations", HttpMethod.Get, owner, $"/v1/projects/{projGuid}/variations", records);
        await ProbeAsync("GET /v1/projects/{projectId:guid}/variations/{variationId:guid}", HttpMethod.Get, owner, $"/v1/projects/{projGuid}/variations/{v1Guid}", records);
        await ProbeAsync("GET /v1/projects/{projectId:guid}/variations/{variationId:guid}/breakdown", HttpMethod.Get, owner, $"/v1/projects/{projGuid}/variations/{v1Guid}/breakdown", records);
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/variations/{variationId:guid}/submit", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/variations/{v1Guid}/submit", records,
            new VariationVersionedRequest(1));
        await ProbeAsync("POST /v1/owner/projects/{projectId:guid}/variations/{variationId:guid}/approve", HttpMethod.Post, owner, $"/v1/owner/projects/{projGuid}/variations/{v1Guid}/approve", records,
            new VariationVersionedRequest(2, ExpectedProposalVersion: 2));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/variations/{variationId:guid}/apply-baseline", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/variations/{v1Guid}/apply-baseline", records,
            new VariationBaselineApplyRequest(agGuidProjectGuid, 3));

        // 2nd variation for reject, approve alias, record-implementation alias & Owner variation creation
        var v2Res = await ProbeAsync("POST /v1/owner/projects/{projectId:guid}/variations", HttpMethod.Post, owner, $"/v1/owner/projects/{projGuid}/variations", records,
            new VariationCreateRequest($"V2-{suffix}", "Owner Tile Change", "Porcelain tiles", 150000_00L, 2));
        var v2Guid = TryGetGuid(v2Res.Json, "variationId") ?? Guid.NewGuid();
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/variations/{variationId:guid}/submit", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/variations/{v2Guid}/submit", records,
            new VariationVersionedRequest(1));
        await ProbeAsync("POST /v1/projects/{projectId:guid}/variations/{variationId:guid}/reject", HttpMethod.Post, owner, $"/v1/projects/{projGuid}/variations/{v2Guid}/reject", records,
            new VariationVersionedRequest(2, ExpectedProposalVersion: 2, RejectionReason: "Too expensive"));
        var v3Res = await ProbeAsync("POST /v1/contractor/projects/{projectId}/variations", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/variations", records,
            new VariationCreateRequest($"V3-{suffix}", "Gutter", "Rainwater gutter", 50000_00L, 1));
        var v3Guid = TryGetGuid(v3Res.Json, "variationId") ?? Guid.NewGuid();
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/variations/{variationId:guid}/submit", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/variations/{v3Guid}/submit", records,
            new VariationVersionedRequest(1));
        await ProbeAsync("POST /v1/owner/projects/{projectId:guid}/variations/{variationId:guid}/approve", HttpMethod.Post, owner, $"/v1/owner/projects/{projGuid}/variations/{v3Guid}/approve", records,
            new VariationVersionedRequest(2, ExpectedProposalVersion: 2));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/variations/{variationId:guid}/approve", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/variations/{v3Guid}/approve", records,
            new VariationBaselineApplyRequest(agGuidProjectGuid, 3));
        var v4Res = await ProbeAsync("POST /v1/contractor/projects/{projectId}/variations", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/variations", records,
            new VariationCreateRequest($"V4-{suffix}", "Gate", "Steel gate", 80000_00L, 2));
        var v4Guid = TryGetGuid(v4Res.Json, "variationId") ?? Guid.NewGuid();
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/variations/{variationId:guid}/submit", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/variations/{v4Guid}/submit", records,
            new VariationVersionedRequest(1));
        await ProbeAsync("POST /v1/owner/projects/{projectId:guid}/variations/{variationId:guid}/approve", HttpMethod.Post, owner, $"/v1/owner/projects/{projGuid}/variations/{v4Guid}/approve", records,
            new VariationVersionedRequest(2, ExpectedProposalVersion: 2));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/variations/{variationId:guid}/record-implementation", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/variations/{v4Guid}/record-implementation", records,
            new VariationBaselineApplyRequest(agGuidProjectGuid, 3));
        await ProbeAsync("GET /v1/contractor/projects/{projectId:guid}/contract-adjustments", HttpMethod.Get, pm, $"/v1/contractor/projects/{projGuid}/contract-adjustments", records);

        // Documents (Draft -> TechReview -> Return -> Revisions -> TechReview -> Publish -> Acknowledge -> Withdraw/Delete)
        var docRes = await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/documents", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/documents", records,
            new DocumentRegisterRequest("Elevation Plan", $"DOC-{suffix}", "ArchitecturalDrawing", "Rev-01", $"org/{orgId}/doc1.pdf", "application/pdf", 2048L, true));
        var docGuid = TryGetGuid(docRes.Json, "documentId") ?? Guid.NewGuid();
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/documents/{documentId:guid}/tech-review", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/documents/{docGuid}/tech-review", records);
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/documents/{documentId:guid}/return", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/documents/{docGuid}/return", records,
            new DocumentReturnRequest("Fix dimension"));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/documents/{documentId:guid}/revisions", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/documents/{docGuid}/revisions", records,
            new DocumentRevisionCreateRequest("Rev-02", $"org/{orgId}/doc2.pdf", "application/pdf", 3072L));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/documents/{documentId:guid}/tech-review", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/documents/{docGuid}/tech-review", records);
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/documents/{documentId:guid}/publish", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/documents/{docGuid}/publish", records);
        await ProbeAsync("GET /v1/projects/{projectId:guid}/documents", HttpMethod.Get, owner, $"/v1/projects/{projGuid}/documents", records);
        await ProbeAsync("GET /v1/projects/{projectId:guid}/documents/{documentId:guid}", HttpMethod.Get, owner, $"/v1/projects/{projGuid}/documents/{docGuid}", records);
        await ProbeAsync("GET /v1/owner/projects/{projectId:guid}/documents/{documentId:guid}/revisions", HttpMethod.Get, owner, $"/v1/owner/projects/{projGuid}/documents/{docGuid}/revisions", records);
        await ProbeAsync("POST /v1/owner/projects/{projectId:guid}/documents/{documentId:guid}/acknowledge", HttpMethod.Post, owner, $"/v1/owner/projects/{projGuid}/documents/{docGuid}/acknowledge", records);
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/documents/{documentId:guid}/withdraw", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/documents/{docGuid}/withdraw", records);
        var draftDocRes = await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/documents", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/documents", records,
            new DocumentRegisterRequest("Temp Draft Doc", $"DOCD-{suffix}", "SafetyManual", "Rev-01", $"org/{orgId}/temp.pdf", "application/pdf", 512L, false));
        var draftDocGuid = TryGetGuid(draftDocRes.Json, "documentId") ?? Guid.NewGuid();
        await ProbeAsync("DELETE /v1/contractor/projects/{projectId:guid}/documents/{documentId:guid}", HttpMethod.Delete, pm, $"/v1/contractor/projects/{projGuid}/documents/{draftDocGuid}", records);

        // Claims & Payment Proofs & Allocations
        var cDraftRes = await ProbeAsync("POST /v1/contractor/projects/{projectId}/claims", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/claims", records,
            new ClaimCreateRequest($"CLMD-{suffix}", "MaterialAdvance", null));
        var cDraftGuid = TryGetGuid(cDraftRes.Json, "claimId") ?? Guid.NewGuid();
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/lines", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/claims/{cDraftGuid}/lines", records,
            new ClaimEligibleLineRequest("Unforeseen", Guid.NewGuid(), "Unforeseen", 50000_00L, "Site dewatering"));

        var c1Res = await ProbeAsync("POST /v1/contractor/projects/{projectId}/claims", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/claims", records,
            new ClaimCreateRequest($"CLM1-{suffix}", "MilestoneStage", msGuid, new ClaimEligibleLineRequest("Milestone", msGuid, "Base", 500000_00L, "Accepted foundation stage")));
        var c1Guid = TryGetGuid(c1Res.Json, "claimId") ?? Guid.NewGuid();
        await ProbeAsync("GET /v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}", HttpMethod.Get, pm, $"/v1/contractor/projects/{projGuid}/claims/{c1Guid}", records);
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/submit", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/claims/{c1Guid}/submit", records,
            new ClaimVersionedRequest(2));
        await ProbeAsync("POST /v1/owner/projects/{projectId:guid}/claims/{claimId:guid}/begin-review", HttpMethod.Post, owner, $"/v1/owner/projects/{projGuid}/claims/{c1Guid}/begin-review", records,
            new ClaimVersionedRequest(3));
        await ProbeAsync("POST /v1/owner/projects/{projectId:guid}/claims/{claimId:guid}/decision", HttpMethod.Post, owner, $"/v1/owner/projects/{projGuid}/claims/{c1Guid}/decision", records,
            new ClaimVersionedRequest(4, Decision: "Approve"));
        await ProbeAsync("GET /v1/owner/projects/{projectId:guid}/claims/{claimId:guid}", HttpMethod.Get, owner, $"/v1/owner/projects/{projGuid}/claims/{c1Guid}", records);
        await ProbeAsync("GET /v1/projects/{projectId:guid}/claims", HttpMethod.Get, owner, $"/v1/projects/{projGuid}/claims", records);
        await ProbeAsync("GET /v1/owner/projects/{projectId:guid}/finance/summary", HttpMethod.Get, owner, $"/v1/owner/projects/{projGuid}/finance/summary", records);

        // Claim Reject + Open Revision
        var c2Res = await ProbeAsync("POST /v1/contractor/projects/{projectId}/claims", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/claims", records,
            new ClaimCreateRequest($"CLM2-{suffix}", "MilestoneStage", v1Guid, new ClaimEligibleLineRequest("Variation", v1Guid, "Variation", 300000_00L, "Porch variation")));
        var c2Guid = TryGetGuid(c2Res.Json, "claimId") ?? Guid.NewGuid();
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/submit", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/claims/{c2Guid}/submit", records, new ClaimVersionedRequest(2));
        await ProbeAsync("POST /v1/owner/projects/{projectId:guid}/claims/{claimId:guid}/decision", HttpMethod.Post, owner, $"/v1/owner/projects/{projGuid}/claims/{c2Guid}/decision", records, new ClaimVersionedRequest(3, Decision: "Reject", RejectionReason: "Missing qty sheet"));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/open-revision", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/claims/{c2Guid}/open-revision", records, new ClaimOpenRevisionRequest($"CLM2R-{suffix}"));

        // Bank remittance + verify-remittance + payment-events/sent + payment-events/received + reconcile on c1 (500_000_00 total)
        var rem1Res = await ProbeAsync("POST /v1/owner/projects/{projectId:guid}/claims/{claimId:guid}/bank-remittance", HttpMethod.Post, owner,
            $"/v1/owner/projects/{projGuid}/claims/{c1Guid}/bank-remittance", records,
            new BankRemittanceRequest($"REF1-{suffix}", "BankTransfer", "Sampath Bank", 250000_00L, DateOnly.FromDateTime(now.UtcDateTime), "slips/rem1.pdf"));
        var pay1Guid = TryGetGuid(rem1Res.Json, "paymentRecordId") ?? Guid.NewGuid();
        await ProbeAsync("GET /v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/remittance", HttpMethod.Get, pm, $"/v1/contractor/projects/{projGuid}/claims/{c1Guid}/remittance", records);
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/verify-remittance", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/claims/{c1Guid}/verify-remittance", records, new VerifyRemittanceRequest(pay1Guid, 250000_00L, "First tranche received"));

        var rem2Res = await ProbeAsync("POST /v1/owner/projects/{projectId:guid}/payment-events/sent", HttpMethod.Post, owner,
            $"/v1/owner/projects/{projGuid}/payment-events/sent", records,
            new PaymentEventSentRequest(c1Guid, $"REF2-{suffix}", "BankTransfer", "Sampath Bank", 250000_00L, DateOnly.FromDateTime(now.UtcDateTime), "slips/rem2.pdf"));
        var pay2Guid = TryGetGuid(rem2Res.Json, "paymentRecordId") ?? Guid.NewGuid();
        await ProbeAsync("GET /v1/owner/projects/{projectId:guid}/payment-events", HttpMethod.Get, owner, $"/v1/owner/projects/{projGuid}/payment-events", records);
        await ProbeAsync("GET /v1/contractor/projects/{projectId:guid}/payment-events", HttpMethod.Get, pm, $"/v1/contractor/projects/{projGuid}/payment-events", records);
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/payment-events/received", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/payment-events/received", records, new PaymentEventReceivedRequest(c1Guid, pay2Guid, 250000_00L, "Confirmed second tranche"));
        await ProbeAsync("GET /v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/payment-allocations", HttpMethod.Get, pm,
            $"/v1/contractor/projects/{projGuid}/claims/{c1Guid}/payment-allocations", records);
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/reconcile", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/claims/{c1Guid}/reconcile", records);

        // Separate approved claim c3 for dispute-remittance and dispute
        var c3Res = await ProbeAsync("POST /v1/contractor/projects/{projectId}/claims", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/claims", records,
            new ClaimCreateRequest($"CLM3-{suffix}", "MilestoneStage", ms2Guid, new ClaimEligibleLineRequest("Milestone", ms2Guid, "Base", 100000_00L, "Roofing advance")));
        var c3Guid = TryGetGuid(c3Res.Json, "claimId") ?? c1Guid;
        var c3Rv1 = TryGetInt(c3Res.Json, "rowVersion") ?? 2;
        var c3SubRes = await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/submit", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/claims/{c3Guid}/submit", records, new ClaimVersionedRequest(c3Rv1));
        var c3Rv2 = TryGetInt(c3SubRes.Json, "rowVersion") ?? 3;
        await ProbeAsync("POST /v1/owner/projects/{projectId:guid}/claims/{claimId:guid}/decision", HttpMethod.Post, owner, $"/v1/owner/projects/{projGuid}/claims/{c3Guid}/decision", records, new ClaimVersionedRequest(c3Rv2, Decision: "Approve"));
        var rem3Res = await ProbeAsync("POST /v1/owner/projects/{projectId:guid}/claims/{claimId:guid}/bank-remittance", HttpMethod.Post, owner,
            $"/v1/owner/projects/{projGuid}/claims/{c3Guid}/bank-remittance", records,
            new BankRemittanceRequest($"REF3-{suffix}", "BankTransfer", "HNB", 50000_00L, DateOnly.FromDateTime(now.UtcDateTime), "slips/rem3.pdf"));
        var pay3Guid = TryGetGuid(rem3Res.Json, "paymentRecordId") ?? pay1Guid;
        var rem4Res = await ProbeAsync("POST /v1/owner/projects/{projectId:guid}/payment-events/sent", HttpMethod.Post, owner,
            $"/v1/owner/projects/{projGuid}/payment-events/sent", records,
            new PaymentEventSentRequest(c3Guid, $"REF4-{suffix}", "BankTransfer", "HNB", 50000_00L, DateOnly.FromDateTime(now.UtcDateTime), "slips/rem4.pdf"));
        var pay4Guid = TryGetGuid(rem4Res.Json, "paymentRecordId") ?? pay2Guid;
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/dispute-remittance", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/claims/{c3Guid}/dispute-remittance", records, new DisputeRemittanceRequest(pay3Guid, "Wrong ref"));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/dispute", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/claims/{c3Guid}/dispute", records, new DisputeRemittanceRequest(pay4Guid, "Audit test note"));

        // Chat Threads & Conversations + Notification Outbox + Announcements Active
        var th1Res = await ProbeAsync("POST /v1/projects/{projectId:guid}/chat/threads", HttpMethod.Post, pm, $"/v1/projects/{projGuid}/chat/threads", records, new ChatOpenThreadRequest("OwnerContractor"));
        var th1Guid = TryGetGuid(th1Res.Json, "threadId") ?? Guid.NewGuid();
        await ProbeAsync("GET /v1/projects/{projectId:guid}/chat/threads", HttpMethod.Get, pm, $"/v1/projects/{projGuid}/chat/threads", records);
        await ProbeAsync("GET /v1/projects/{projectId:guid}/chat/threads/{threadId:guid}", HttpMethod.Get, owner, $"/v1/projects/{projGuid}/chat/threads/{th1Guid}", records);
        await ProbeAsync("POST /v1/projects/{projectId:guid}/chat/threads/{threadId:guid}/join", HttpMethod.Post, owner, $"/v1/projects/{projGuid}/chat/threads/{th1Guid}/join", records);
        var msg1Res = await ProbeAsync("POST /v1/projects/{projectId:guid}/chat/threads/{threadId:guid}/messages", HttpMethod.Post, pm, $"/v1/projects/{projGuid}/chat/threads/{th1Guid}/messages", records,
            new ChatPostMessageRequest("Initial site message"));
        var msg1Guid = TryGetGuid(msg1Res.Json, "messageId") ?? Guid.NewGuid();
        await ProbeAsync("GET /v1/projects/{projectId:guid}/chat/threads/{threadId:guid}/messages", HttpMethod.Get, owner, $"/v1/projects/{projGuid}/chat/threads/{th1Guid}/messages", records);
        await ProbeAsync("POST /v1/projects/{projectId:guid}/chat/threads/{threadId:guid}/messages/{messageId:guid}/revisions", HttpMethod.Post, pm, $"/v1/projects/{projGuid}/chat/threads/{th1Guid}/messages/{msg1Guid}/revisions", records,
            new ChatReviseMessageRequest("Corrected site message"));

        await ProbeAsync("POST /v1/projects/{projectId}/chat/threads/{threadId}/ai/translate", HttpMethod.Post, owner,
            $"/v1/projects/{projGuid}/chat/threads/{th1Guid}/ai/translate", records,
            new { text = "இன்று காலை கான்கிரீட் போடப்பட்டது", targetLocale = "en" });
        await ProbeAsync("POST /v1/projects/{projectId}/chat/translate", HttpMethod.Post, owner,
            $"/v1/projects/{projGuid}/chat/translate", records,
            new { text = "Good morning, work proceeding well", targetLocale = "ta" });
        await ProbeAsync("POST /v1/owner/projects/{projectId}/chat/translate", HttpMethod.Post, owner,
            $"/v1/owner/projects/{projGuid}/chat/translate", records,
            new { text = "Work proceeding on schedule", targetLocale = "si" });

        await ProbeAsync("POST /v1/projects/{projectId}/chat/threads/{threadId}/ai/formalize", HttpMethod.Post, pm,
            $"/v1/projects/{projGuid}/chat/threads/{th1Guid}/ai/formalize", records,
            new { draftText = "done pouring 8 columns today 14 guys worked", targetLocale = "en" });
        await ProbeAsync("POST /v1/projects/{projectId}/chat/formalize", HttpMethod.Post, pm,
            $"/v1/projects/{projGuid}/chat/formalize", records,
            new { draftText = "done pouring 8 columns today 14 guys worked", targetLocale = "en" });
        await ProbeAsync("POST /v1/owner/projects/{projectId}/chat/formalize", HttpMethod.Post, owner,
            $"/v1/owner/projects/{projGuid}/chat/formalize", records,
            new { draftText = "checking if roof tiles arrived", targetLocale = "en" });
        var convRes = await ProbeAsync("POST /v1/projects/{projectId:guid}/conversations", HttpMethod.Post, pm, $"/v1/projects/{projGuid}/conversations", records, new ChatOpenThreadRequest("ContractorTeam"));
        var convGuid = TryGetGuid(convRes.Json, "threadId") ?? th1Guid;
        await ProbeAsync("GET /v1/projects/{projectId:guid}/conversations", HttpMethod.Get, pm, $"/v1/projects/{projGuid}/conversations", records);
        await ProbeAsync("GET /v1/projects/{projectId:guid}/conversations/{threadId:guid}", HttpMethod.Get, pm, $"/v1/projects/{projGuid}/conversations/{convGuid}", records);
        await ProbeAsync("POST /v1/projects/{projectId:guid}/conversations/{threadId:guid}/join", HttpMethod.Post, sup, $"/v1/projects/{projGuid}/conversations/{convGuid}/join", records);
        await ProbeAsync("POST /v1/projects/{projectId:guid}/conversations/{threadId:guid}/messages", HttpMethod.Post, pm, $"/v1/projects/{projGuid}/conversations/{convGuid}/messages", records, new ChatPostMessageRequest("Team note"));
        await ProbeAsync("GET /v1/projects/{projectId:guid}/conversations/{threadId:guid}/messages", HttpMethod.Get, sup, $"/v1/projects/{projGuid}/conversations/{convGuid}/messages", records);

        var outRes = await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/notification-outbox", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/notification-outbox", records,
            new NotificationOutboxEnqueueRequest(th1Guid, msg1Guid, sup2Guid, "InApp"));
        var outGuid = TryGetGuid(outRes.Json, "outboxEntryId") ?? TryGetGuid(outRes.Json, "entryId") ?? Guid.NewGuid();
        await ProbeAsync("GET /v1/contractor/projects/{projectId:guid}/notification-outbox", HttpMethod.Get, pm, $"/v1/contractor/projects/{projGuid}/notification-outbox", records);
        await ProbeAsync("GET /v1/contractor/projects/{projectId:guid}/notification-outbox/{entryId:guid}", HttpMethod.Get, pm, $"/v1/contractor/projects/{projGuid}/notification-outbox/{outGuid}", records);
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/notification-outbox/{entryId:guid}/retry", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/notification-outbox/{outGuid}/retry", records,
            new NotificationOutboxRetryRequest(true));
        await ProbeAsync("GET /v1/announcements/active", HttpMethod.Get, pm, "/v1/announcements/active", records);

        // Staffing & Invites ({guid}) + Forecast Snapshots
        var saAssignRes = await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/staff-assignments", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/staff-assignments", records,
            new StaffAssignRequest(sup2Guid));
        var saAssignGuid = TryGetGuid(saAssignRes.Json, "assignmentId") ?? Guid.NewGuid();
        await ProbeAsync("GET /v1/contractor/projects/{projectId:guid}/staff-assignments", HttpMethod.Get, pm, $"/v1/contractor/projects/{projGuid}/staff-assignments", records);
        await ProbeAsync("GET /v1/contractor/projects/{projectId:guid}/staff-assignments/{assignmentId:guid}", HttpMethod.Get, pm, $"/v1/contractor/projects/{projGuid}/staff-assignments/{saAssignGuid}", records);
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/staff-assignments/{assignmentId:guid}/revoke", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/staff-assignments/{saAssignGuid}/revoke", records);

        var siAcceptRes = await ProbeAsync("POST /v1/contractor/staff-invites", HttpMethod.Post, pm, "/v1/contractor/staff-invites", records,
            new StaffInviteCreateRequest($"si1-{suffix}@buildzync.test", "+94776661111", "Sup A", $"tok1_{suffix}"));
        var siAcceptGuid = TryGetGuid(siAcceptRes.Json, "invitationId") ?? Guid.NewGuid();
        await ProbeAsync("GET /v1/contractor/staff-invites", HttpMethod.Get, pm, "/v1/contractor/staff-invites", records);
        await ProbeAsync("POST /v1/contractor/staff-invites/{invitationId:guid}/accept", HttpMethod.Post, sup2, $"/v1/contractor/staff-invites/{siAcceptGuid}/accept", records, new StaffInviteAcceptRequest(siAcceptGuid));
        var siExpRes = await ProbeAsync("POST /v1/contractor/staff-invites", HttpMethod.Post, pm, "/v1/contractor/staff-invites", records,
            new StaffInviteCreateRequest($"si2-{suffix}@buildzync.test", "+94776662222", "Sup B", $"tok2_{suffix}"));
        var siExpGuid = TryGetGuid(siExpRes.Json, "invitationId") ?? Guid.NewGuid();
        await ProbeAsync("POST /v1/contractor/staff-invites/{invitationId:guid}/expire", HttpMethod.Post, pm, $"/v1/contractor/staff-invites/{siExpGuid}/expire", records, new StaffInviteExpireRequest(now.AddDays(30)));
        var siRevRes = await ProbeAsync("POST /v1/contractor/staff-invites", HttpMethod.Post, pm, "/v1/contractor/staff-invites", records,
            new StaffInviteCreateRequest($"si3-{suffix}@buildzync.test", "+94776663333", "Sup C", $"tok3_{suffix}"));
        var siRevGuid = TryGetGuid(siRevRes.Json, "invitationId") ?? Guid.NewGuid();
        await ProbeAsync("POST /v1/contractor/staff-invites/{invitationId:guid}/revoke", HttpMethod.Post, pm, $"/v1/contractor/staff-invites/{siRevGuid}/revoke", records);

        var fcBaseRes = await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/forecast-snapshots/baseline", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/forecast-snapshots/baseline", records,
            new ForecastBaselineCreateRequest("Initial baseline"));
        var fcBaseGuid = TryGetGuid(fcBaseRes.Json, "snapshotId") ?? Guid.NewGuid();
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/forecast-snapshots/revisions", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/forecast-snapshots/revisions", records,
            new ForecastRevisionCreateRequest(fcBaseGuid, 1, "Mid-month update"));
        await ProbeAsync("GET /v1/contractor/projects/{projectId:guid}/forecast-snapshots", HttpMethod.Get, pm, $"/v1/contractor/projects/{projGuid}/forecast-snapshots", records);
        await ProbeAsync("GET /v1/contractor/projects/{projectId:guid}/forecast-snapshots/{snapshotId:guid}", HttpMethod.Get, pm, $"/v1/contractor/projects/{projGuid}/forecast-snapshots/{fcBaseGuid}", records);

        // Handover & Project Completion
        var h1Res = await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/handover", HttpMethod.Post, pm, $"/v1/contractor/projects/{projGuid}/handover", records);
        var h1Guid = TryGetGuid(h1Res.Json, "handoverId") ?? Guid.NewGuid();
        foreach (var code in HandoverService.DefaultChecklistCodes)
        {
            await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/handover/{handoverId:guid}/checklist/complete", HttpMethod.Post, pm,
                $"/v1/contractor/projects/{projGuid}/handover/{h1Guid}/checklist/complete", records, new HandoverChecklistCompleteRequest(code));
        }
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/handover/{handoverId:guid}/documents", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/handover/{h1Guid}/documents", records, new HandoverAttachDocumentRequest("CompletionCertificate", $"org/{orgId}/cert.pdf", "application/pdf", 2048));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/handover/{handoverId:guid}/documents", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/handover/{h1Guid}/documents", records, new HandoverAttachDocumentRequest("WarrantyPack", $"org/{orgId}/warranty.pdf", "application/pdf", 2048));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/handover/{handoverId:guid}/publish", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/handover/{h1Guid}/publish", records);
        await ProbeAsync("POST /v1/owner/projects/{projectId:guid}/handover/return", HttpMethod.Post, owner,
            $"/v1/owner/projects/{projGuid}/handover/return", records, new HandoverReturnRequest("Include gate remote manual"));
        var h2Res = await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/handover/{handoverId:guid}/open-correction", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/handover/{h1Guid}/open-correction", records);
        var h2Guid = TryGetGuid(h2Res.Json, "handoverId") ?? h1Guid;
        foreach (var code in HandoverService.DefaultChecklistCodes)
        {
            await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/handover/{handoverId:guid}/checklist/complete", HttpMethod.Post, pm,
                $"/v1/contractor/projects/{projGuid}/handover/{h2Guid}/checklist/complete", records, new HandoverChecklistCompleteRequest(code));
        }
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/handover/{handoverId:guid}/documents", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/handover/{h2Guid}/documents", records, new HandoverAttachDocumentRequest("CompletionCertificate", $"org/{orgId}/cert2.pdf", "application/pdf", 2048));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/handover/{handoverId:guid}/documents", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/handover/{h2Guid}/documents", records, new HandoverAttachDocumentRequest("WarrantyPack", $"org/{orgId}/warranty2.pdf", "application/pdf", 2048));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/handover/{handoverId:guid}/publish", HttpMethod.Post, pm,
            $"/v1/contractor/projects/{projGuid}/handover/{h2Guid}/publish", records);
        await ProbeAsync("POST /v1/owner/projects/{projectId:guid}/handover/{handoverId:guid}/respond", HttpMethod.Post, owner,
            $"/v1/owner/projects/{projGuid}/handover/{h2Guid}/respond", records, new HandoverRespondRequest("Accept"));
        await ProbeAsync("GET /v1/projects/{projectId:guid}/handover", HttpMethod.Get, owner, $"/v1/projects/{projGuid}/handover", records);
        await ProbeAsync("GET /v1/projects/{projectId:guid}/handover/{handoverId:guid}", HttpMethod.Get, owner, $"/v1/projects/{projGuid}/handover/{h2Guid}", records);

        // Also test /handover/accept on a 2nd handover project or verify current state
        var pHndAcceptGuid = Guid.NewGuid();
        var pHndAcceptDbId = $"prj_{pHndAcceptGuid:N}";
        using (var sc2 = factory.Services.CreateScope())
        {
            var db2 = sc2.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            db2.Projects.Add(new Project { Id = pHndAcceptDbId, OwnerUserId = ownerId, AwardedContractorOrgId = orgId, Title = $"Hnd2 {suffix}", ProjectCode = $"HND-{suffix}", ProjectType = "Residential", Location = "Colombo", District = "Colombo", ApprovedContractMinorUnits = 1000000L, Status = "Active", CreatedAt = now, UpdatedAt = now });
            db2.Set<ProjectMembership>().AddRange(
                new ProjectMembership { Id = $"pmo2_{suffix}", ProjectId = pHndAcceptDbId, UserId = ownerId, Role = AccountCategories.ProjectOwner, Status = "Active", CreatedAt = now },
                new ProjectMembership { Id = $"pmp2_{suffix}", ProjectId = pHndAcceptDbId, UserId = pmId, OrgId = orgId, Role = AccountCategories.ContractorPm, Status = "Active", CreatedAt = now });
            await db2.SaveChangesAsync();
        }
        var h3Res = await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/handover", HttpMethod.Post, pm, $"/v1/contractor/projects/{pHndAcceptGuid}/handover", records);
        var h3Guid = TryGetGuid(h3Res.Json, "handoverId") ?? Guid.NewGuid();
        foreach (var code in HandoverService.DefaultChecklistCodes)
            await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/handover/{handoverId:guid}/checklist/complete", HttpMethod.Post, pm, $"/v1/contractor/projects/{pHndAcceptGuid}/handover/{h3Guid}/checklist/complete", records, new HandoverChecklistCompleteRequest(code));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/handover/{handoverId:guid}/documents", HttpMethod.Post, pm, $"/v1/contractor/projects/{pHndAcceptGuid}/handover/{h3Guid}/documents", records, new HandoverAttachDocumentRequest("CompletionCertificate", $"org/{orgId}/c3.pdf", "application/pdf", 1024));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/handover/{handoverId:guid}/documents", HttpMethod.Post, pm, $"/v1/contractor/projects/{pHndAcceptGuid}/handover/{h3Guid}/documents", records, new HandoverAttachDocumentRequest("WarrantyPack", $"org/{orgId}/w3.pdf", "application/pdf", 1024));
        await ProbeAsync("POST /v1/contractor/projects/{projectId:guid}/handover/{handoverId:guid}/publish", HttpMethod.Post, pm, $"/v1/contractor/projects/{pHndAcceptGuid}/handover/{h3Guid}/publish", records);
        await ProbeAsync("POST /v1/owner/projects/{projectId:guid}/handover/accept", HttpMethod.Post, owner, $"/v1/owner/projects/{pHndAcceptGuid}/handover/accept", records);
        await ProbeAsync("GET /v1/projects/{projectId:guid}/complete-readiness", HttpMethod.Get, pm, $"/v1/projects/{projGuid}/complete-readiness", records);
        await ProbeAsync("POST /v1/projects/{projectId:guid}/complete", HttpMethod.Post, pm, $"/v1/projects/{projGuid}/complete", records, new ProjectCompleteRequest(h2Guid, true));

        // =========================================================================
        // 7. ALL ADMIN GOVERNANCE, DIRECTORY & AUDIT ROUTES (Both GUID & String)
        // =========================================================================
        await ProbeAsync("GET /v1/admin/dashboard", HttpMethod.Get, admin, "/v1/admin/dashboard", records);
        await ProbeAsync("GET /v1/admin/verification-queue", HttpMethod.Get, admin, "/v1/admin/verification-queue", records);
        await ProbeAsync("GET /v1/admin/tenders", HttpMethod.Get, admin, "/v1/admin/tenders", records);
        await ProbeAsync("GET /v1/admin/users", HttpMethod.Get, admin, "/v1/admin/users", records);
        await ProbeAsync("GET /v1/admin/users/{userId}", HttpMethod.Get, admin, $"/v1/admin/users/{supGuid}", records);
        await ProbeAsync("GET /v1/admin/users/{userId}", HttpMethod.Get, admin, $"/v1/admin/users/{supId}", records);
        await ProbeAsync("POST /v1/admin/users/{userId:guid}/suspend", HttpMethod.Post, admin, $"/v1/admin/users/{sup2Guid}/suspend", records,
            new AdminAccountRestrictionRequest("Audit test suspend", 1));
        await ProbeAsync("POST /v1/admin/users/{userId}/reactivate", HttpMethod.Post, admin, $"/v1/admin/users/{sup2Guid}/reactivate", records,
            new AdminAccountRestrictionRequest("Audit test clear", 2));
        await ProbeAsync("POST /v1/admin/users/{userId}/restrict", HttpMethod.Post, admin, $"/v1/admin/users/{sup2Guid}/restrict", records,
            new AdminAccountRestrictionRequest("Audit test restrict", 3));
        await ProbeAsync("POST /v1/admin/users/{userId}/reactivate", HttpMethod.Post, admin, $"/v1/admin/users/{sup2Guid}/reactivate", records,
            new AdminAccountRestrictionRequest("Audit test restore", 4));
        await ProbeAsync("POST /v1/admin/users/{userId}/restrict", HttpMethod.Post, admin, $"/v1/admin/users/{sup2Id}/restrict", records,
            new { reason = "String restrict test", expectedRowVersion = 5 });
        await ProbeAsync("POST /v1/admin/users/{userId}/reactivate", HttpMethod.Post, admin, $"/v1/admin/users/{sup2Id}/reactivate", records,
            new { reason = "String reactivate test", expectedRowVersion = 6 });

        await ProbeAsync("GET /v1/admin/organisations", HttpMethod.Get, admin, "/v1/admin/organisations", records);
        await ProbeAsync("GET /v1/admin/organisations/{organisationId:guid}", HttpMethod.Get, admin, $"/v1/admin/organisations/{orgGuid}", records);
        await ProbeAsync("POST /v1/admin/organisations/{organisationId:guid}/suspend", HttpMethod.Post, admin, $"/v1/admin/organisations/{orgGuid}/suspend", records,
            new AdminAccountRestrictionRequest("Temp org review", 1));
        await ProbeAsync("POST /v1/admin/organisations/{organisationId:guid}/reactivate", HttpMethod.Post, admin, $"/v1/admin/organisations/{orgGuid}/reactivate", records,
            new AdminAccountRestrictionRequest("Temp org cleared", 2));

        await ProbeAsync("GET /v1/admin/projects", HttpMethod.Get, admin, "/v1/admin/projects", records);
        await ProbeAsync("GET /v1/admin/projects/{projectId}", HttpMethod.Get, admin, $"/v1/admin/projects/{projGuid}", records);
        await ProbeAsync("GET /v1/admin/projects/{projectId}", HttpMethod.Get, admin, $"/v1/admin/projects/{strProjectId}", records);
        await ProbeAsync("GET /v1/admin/projects/{projectId:guid}/compliance-docs", HttpMethod.Get, admin, $"/v1/admin/projects/{projGuid}/compliance-docs", records);

        var annRes = await ProbeAsync("POST /v1/admin/announcements", HttpMethod.Post, admin, "/v1/admin/announcements", records,
            new AdminAnnouncementCreateRequest($"Maintenance {suffix}", "Scheduled downtime tonight", "AllEligibleUsers"));
        var annGuid = TryGetGuid(annRes.Json, "announcementId") ?? Guid.NewGuid();
        await ProbeAsync("GET /v1/admin/announcements", HttpMethod.Get, admin, "/v1/admin/announcements", records);
        await ProbeAsync("GET /v1/admin/announcements/{announcementId:guid}", HttpMethod.Get, admin, $"/v1/admin/announcements/{annGuid}", records);
        await ProbeAsync("POST /v1/admin/announcements/{announcementId:guid}/configure", HttpMethod.Post, admin, $"/v1/admin/announcements/{annGuid}/configure", records,
            new AdminAnnouncementConfigureRequest($"Maintenance Updated {suffix}", "Updated schedule", "AllEligibleUsers"));
        await ProbeAsync("PATCH /v1/admin/announcements/{announcementId:guid}", HttpMethod.Patch, admin, $"/v1/admin/announcements/{annGuid}", records,
            new AdminAnnouncementConfigureRequest($"Maintenance Patch {suffix}", "Patched body", "AllEligibleUsers"));
        await ProbeAsync("POST /v1/admin/announcements/{announcementId:guid}/validate", HttpMethod.Post, admin, $"/v1/admin/announcements/{annGuid}/validate", records);
        await ProbeAsync("POST /v1/admin/announcements/{announcementId}/publish", HttpMethod.Post, admin, $"/v1/admin/announcements/{annGuid}/publish", records);
        var attListRes = await ProbeAsync("GET /v1/admin/announcements/{announcementId:guid}/delivery-attempts", HttpMethod.Get, admin, $"/v1/admin/announcements/{annGuid}/delivery-attempts", records);
        await ProbeAsync("GET /v1/admin/announcements/{announcementId}/delivery", HttpMethod.Get, admin, $"/v1/admin/announcements/{annGuid}/delivery", records);
        var attAdmGuid = TryArrayItemGuid(attListRes.Json, null, 0, "attemptId") ?? Guid.NewGuid();
        await ProbeAsync("POST /v1/admin/announcements/{announcementId:guid}/delivery-attempts/{attemptId:guid}/retry", HttpMethod.Post, admin,
            $"/v1/admin/announcements/{annGuid}/delivery-attempts/{attAdmGuid}/retry", records, new AdminAnnouncementDeliveryRetryRequest(true));
        await ProbeAsync("POST /v1/admin/announcements/{announcementId:guid}/delivery-aggregate", HttpMethod.Post, admin,
            $"/v1/admin/announcements/{annGuid}/delivery-aggregate", records);
        await ProbeAsync("POST /v1/admin/announcements/{announcementId:guid}/withdraw", HttpMethod.Post, admin,
            $"/v1/admin/announcements/{annGuid}/withdraw", records, new AdminAnnouncementWithdrawRequest("Maintenance complete"));

        // String-ID announcement in DB so non-GUID publish/delivery work end-to-end too
        var strAnnId = $"ann_str_{suffix}";
        using (var scAnn = factory.Services.CreateScope())
        {
            var dba = scAnn.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            dba.Set<PlatformAnnouncement>().Add(new PlatformAnnouncement { Id = strAnnId, Title = "Str Notice", Message = "Body", TargetRoles = "[\"All Users\"]", Priority = "Standard", BannerColor = "Orange", IsActive = false, ValidFrom = now, ValidUntil = now.AddDays(10), CreatedByAdminId = adminId, CreatedAt = now });
            await dba.SaveChangesAsync();
        }
        await ProbeAsync("POST /v1/admin/announcements/{announcementId}/publish", HttpMethod.Post, admin, $"/v1/admin/announcements/{strAnnId}/publish", records);
        await ProbeAsync("GET /v1/admin/announcements/{announcementId}/delivery", HttpMethod.Get, admin, $"/v1/admin/announcements/{strAnnId}/delivery", records);
        await ProbeAsync("POST /v1/admin/announcements/deliveries/{deliveryId}/retry", HttpMethod.Post, admin, $"/v1/admin/announcements/deliveries/{strDeliveryAttemptId}/retry", records);

        // Settings
        var setKey = $"sweep.flag.{suffix}";
        await ProbeAsync("POST /v1/admin/settings", HttpMethod.Post, admin, "/v1/admin/settings", records,
            new AdminSettingUpsertRequest(setKey, "OperationalToggle", "enabled"));
        await ProbeAsync("GET /v1/admin/settings", HttpMethod.Get, admin, "/v1/admin/settings", records);
        await ProbeAsync("PATCH /v1/admin/settings/{settingKey}", HttpMethod.Patch, admin, $"/v1/admin/settings/{setKey}", records,
            new AdminSettingUpsertRequest(setKey, "OperationalToggle", "disabled", 1));
        await ProbeAsync("POST /v1/admin/settings/{settingKey}/deactivate", HttpMethod.Post, admin, $"/v1/admin/settings/{setKey}/deactivate", records,
            new AdminSettingDeactivateRequest(2));

        // Directory notifications, templates, policies, categories, profile, audit
        await ProbeAsync("GET /v1/admin/notifications", HttpMethod.Get, admin, "/v1/admin/notifications", records);
        await ProbeAsync("POST /v1/admin/notifications/{notificationId}/read", HttpMethod.Post, admin, $"/v1/admin/notifications/{strNotifId}/read", records);
        await ProbeAsync("POST /v1/admin/notifications/read-all", HttpMethod.Post, admin, "/v1/admin/notifications/read-all", records);
        var tplRes = await ProbeAsync("POST /v1/admin/notification-templates", HttpMethod.Post, admin, "/v1/admin/notification-templates", records,
            new { name = $"TPL_{suffix}", channel = "Email", subject = "Alert", body = "Hello {{name}}" });
        var tplId = TryGetString(tplRes.Json, "id") ?? "tpl_missing";
        await ProbeAsync("GET /v1/admin/notification-templates", HttpMethod.Get, admin, "/v1/admin/notification-templates", records);
        await ProbeAsync("PATCH /v1/admin/notification-templates/{templateId}", HttpMethod.Patch, admin, $"/v1/admin/notification-templates/{tplId}", records,
            new { subject = "Updated Alert" });
        await ProbeAsync("POST /v1/admin/notification-templates/{templateId}/publish", HttpMethod.Post, admin, $"/v1/admin/notification-templates/{tplId}/publish", records);

        await ProbeAsync("POST /v1/admin/policies", HttpMethod.Post, admin, "/v1/admin/policies", records,
            new { title = $"Privacy {suffix}", category = "PrivacyPolicy", targetPortal = "AllPortals", markdownContent = "# Privacy", version = "1.0" });
        await ProbeAsync("GET /v1/admin/policies", HttpMethod.Get, admin, "/v1/admin/policies", records);

        var catRes = await ProbeAsync("POST /v1/admin/categories", HttpMethod.Post, admin, "/v1/admin/categories", records,
            new { code = $"CAT_{suffix.ToUpperInvariant()}", nameEn = "Solar", nameTa = "சூரிய", nameSi = "සූර්ය", iconName = "solar_power" });
        var catId = TryGetString(catRes.Json, "id") ?? "cat_missing";
        await ProbeAsync("GET /v1/admin/categories", HttpMethod.Get, admin, "/v1/admin/categories", records);
        await ProbeAsync("POST /v1/admin/categories/{categoryId}/toggle", HttpMethod.Post, admin, $"/v1/admin/categories/{catId}/toggle", records);
        await ProbeAsync("GET /v1/admin/profile", HttpMethod.Get, admin, "/v1/admin/profile", records);
        await ProbeAsync("PATCH /v1/admin/profile", HttpMethod.Patch, admin, "/v1/admin/profile", records,
            new { fullName = "Sweep Admin Updated", phone = "+94779990000" });

        var audGovRes = await ProbeAsync("GET /v1/admin/audit", HttpMethod.Get, admin, "/v1/admin/audit", records);
        var audGovId = TryArrayItemGuid(audGovRes.Json, null, 0, "auditEventId") ?? Guid.NewGuid();
        await ProbeAsync("GET /v1/admin/audit/{eventId:guid}", HttpMethod.Get, admin, $"/v1/admin/audit/{audGovId}", records);
        var audPgRes = await ProbeAsync("GET /v1/admin/audit-logs", HttpMethod.Get, admin, "/v1/admin/audit-logs", records);
        var audPgId = TryArrayItemString(audPgRes.Json, "items", 0, "id") ?? "aud_missing";
        await ProbeAsync("GET /v1/admin/audit-logs/{auditEventId}", HttpMethod.Get, admin, $"/v1/admin/audit-logs/{audPgId}", records);

        // =========================================================================
        // VERIFY 100% ENDPOINT COVERAGE & WRITE REPORT
        // =========================================================================
        var endpointDataSource = factory.Services.GetRequiredService<EndpointDataSource>();
        var allLiveKeys = endpointDataSource.Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(ep =>
            {
                var raw = ep.RoutePattern.RawText ?? string.Empty;
                if (!raw.StartsWith("/v1", StringComparison.OrdinalIgnoreCase) &&
                    !raw.StartsWith("/health", StringComparison.OrdinalIgnoreCase))
                {
                    return Array.Empty<string>();
                }
                var norm = "/" + raw.Trim('/');
                var methods = ep.Metadata.OfType<HttpMethodMetadata>().SelectMany(m => m.HttpMethods).DefaultIfEmpty("GET");
                return methods.Select(m => $"{m.ToUpperInvariant()} {norm}");
            })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var testedKeys = records.Select(r => $"{r.Verb.ToUpperInvariant()} {r.RoutePattern}").ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missedKeys = allLiveKeys.Where(k => !testedKeys.Contains(k)).ToList();

        var bestByRoute = records
            .GroupBy(r => $"{r.Verb.ToUpperInvariant()} {r.RoutePattern}", StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderBy(x => x.StatusCode is >= 200 and < 300 ? 0 : x.StatusCode < 500 ? 1 : 2).ThenBy(x => x.StatusCode).First())
            .OrderBy(r => r.RoutePattern)
            .ThenBy(r => r.Verb)
            .ToList();

        var pass2xx = bestByRoute.Count(r => r.StatusCode is >= 200 and < 300);
        var status4xx = bestByRoute.Count(r => r.StatusCode is >= 400 and < 500);
        var status5xx = bestByRoute.Count(r => r.StatusCode >= 500);

        output.WriteLine($"TOTAL_LIVE_ROUTES={allLiveKeys.Count}");
        output.WriteLine($"TESTED_ROUTES={bestByRoute.Count}");
        output.WriteLine($"MISSED_ROUTES={missedKeys.Count}");
        output.WriteLine($"PASSED_2XX={pass2xx}");
        output.WriteLine($"CLIENT_OR_GATE_4XX={status4xx}");
        output.WriteLine($"SERVER_5XX={status5xx}");

        foreach (var missed in missedKeys)
        {
            output.WriteLine($"MISSED: {missed}");
        }
        foreach (var bad in bestByRoute.Where(r => r.StatusCode >= 300))
        {
            output.WriteLine($"NON-2XX [{bad.StatusCode}] {bad.Verb} {bad.RoutePattern} -> {bad.ActualPath} | {bad.Note}");
        }
        foreach (var det in records.Where(r => r.StatusCode >= 300))
        {
            output.WriteLine($"DETAIL_NON2XX [{det.StatusCode}] {det.Verb} {det.ActualPath} | {det.Note}");
        }

        var reportPath = Environment.GetEnvironmentVariable(AuditReportPathEnvVar);
        if (!string.IsNullOrWhiteSpace(reportPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
            var lines = new List<string> { "Verb\tRoutePattern\tActualPath\tStatusCode\tNote" };
            lines.AddRange(bestByRoute.Select(r => $"{r.Verb}\t{r.RoutePattern}\t{r.ActualPath}\t{r.StatusCode}\t{r.Note.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ')}"));
            foreach (var missed in missedKeys)
                lines.Add($"MISSED\t{missed}\t-\t0\tNot called");
            await File.WriteAllLinesAsync(reportPath, lines, Encoding.UTF8);
        }

        Assert.Empty(missedKeys);
        Assert.Equal(0, status5xx);
    }

    private sealed record ProbeHttpOutcome(int StatusCode, string? Etag, JsonElement? Json);

    private static async Task<ProbeHttpOutcome> ProbeAsync(
        string routeKey,
        HttpMethod method,
        HttpClient client,
        string path,
        List<ProbeRecord> records,
        object? body = null,
        Dictionary<string, string>? headers = null)
    {
        var split = routeKey.Split(' ', 2);
        var verb = split[0];
        var pattern = split[1];

        using var req = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }
        if (headers is not null)
        {
            foreach (var kv in headers)
            {
                req.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
            }
        }

        using var resp = await client.SendAsync(req);
        var text = await resp.Content.ReadAsStringAsync();
        JsonElement? parsed = null;
        if (!string.IsNullOrWhiteSpace(text))
        {
            try
            {
                using var doc = JsonDocument.Parse(text);
                parsed = doc.RootElement.Clone();
            }
            catch
            {
                // Ignore non-JSON bodies
            }
        }

        var snippet = text.Length > 240 ? text[..240] : text;
        records.Add(new ProbeRecord(verb, pattern, path, (int)resp.StatusCode, snippet));
        var etag = resp.Headers.ETag?.Tag;
        return new ProbeHttpOutcome((int)resp.StatusCode, etag, parsed);
    }

    private static AuthSession Session(string id, string userId, string familyId, DateTimeOffset now, bool mfa) => new()
    {
        Id = id, UserId = userId, FamilyId = familyId, RefreshTokenHash = $"hash_{id}",
        CreatedAt = now, ExpiresAt = now.AddHours(2), FamilyExpiresAt = now.AddDays(1),
        UserTokenVersion = 1, MfaVerifiedAt = mfa ? now : null, LastUsedAt = now
    };

    private static HttpClient AuthedClient(WebApplicationFactory<Program> factory, string jwt)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        return client;
    }

    private static string? TryGetString(JsonElement? root, params string[] path)
    {
        if (root is not JsonElement cur) return null;
        foreach (var seg in path)
        {
            if (cur.ValueKind != JsonValueKind.Object) return null;
            if (!TryGetPropertyCI(cur, seg, out var next)) return null;
            cur = next;
        }
        return cur.ValueKind == JsonValueKind.String ? cur.GetString() : cur.ValueKind == JsonValueKind.Number ? cur.GetRawText() : null;
    }

    private static int? TryGetInt(JsonElement? root, params string[] path)
    {
        var s = TryGetString(root, path);
        return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : null;
    }

    private static Guid? TryGetGuid(JsonElement? root, params string[] path)
    {
        var s = TryGetString(root, path);
        return Guid.TryParse(s, out var g) ? g : null;
    }

    private static string? TryArrayItemString(JsonElement? root, string? arrayProp, int index, string field)
    {
        if (root is not JsonElement cur) return null;
        if (!string.IsNullOrEmpty(arrayProp))
        {
            if (cur.ValueKind != JsonValueKind.Object || !TryGetPropertyCI(cur, arrayProp, out cur)) return null;
        }
        if (cur.ValueKind != JsonValueKind.Array || cur.GetArrayLength() <= index) return null;
        var elem = cur[index];
        if (elem.ValueKind != JsonValueKind.Object || !TryGetPropertyCI(elem, field, out var val)) return null;
        return val.ValueKind == JsonValueKind.String ? val.GetString() : val.GetRawText();
    }

    private static Guid? TryArrayItemGuid(JsonElement? root, string? arrayProp, int index, string field)
    {
        var s = TryArrayItemString(root, arrayProp, index, field);
        return Guid.TryParse(s, out var g) ? g : null;
    }

    private static bool TryGetPropertyCI(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.TryGetProperty(name, out value)) return true;
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }
        value = default;
        return false;
    }
}
