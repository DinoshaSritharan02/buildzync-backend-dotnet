using System.Security.Cryptography;
using System.Text;
using BuildZync.Application.Identity.Onboarding;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Procurement;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.ReferenceData;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Workforce;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BuildZync.Infrastructure.Persistence.Seeding;

/// <summary>
/// Idempotent Development database seeder providing realistic Sri Lankan construction
/// marketplace, tendering, active execution, commercial, and governance records across PostgreSQL.
/// </summary>
public static class BuildZyncPlatformSeeder
{
    private static readonly DateTimeOffset BaseSeedTime = new(2026, 11, 1, 8, 0, 0, TimeSpan.Zero);

    public static async Task SeedIfDevelopmentAsync(
        IServiceProvider services,
        IHostEnvironment environment,
        bool isDirectApiHost,
        CancellationToken cancellationToken = default)
    {
        if (!environment.IsDevelopment() || !isDirectApiHost)
        {
            return;
        }

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
        var passwordHasher = scope.ServiceProvider.GetRequiredService<IContractorPasswordHasher>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>()
            .CreateLogger(nameof(BuildZyncPlatformSeeder));

        await SeedDatabaseAsync(db, passwordHasher, logger, cancellationToken);
    }

    public static async Task SeedDatabaseAsync(
        BuildZyncDbContext db,
        IContractorPasswordHasher passwordHasher,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        await SeedServiceCategoriesAsync(db, cancellationToken);
        var userOrganisationAssignments = await SeedUsersAndExternalIdentitiesAsync(db, passwordHasher, cancellationToken);
        await SeedOrganisationsAndPortfoliosAsync(db, cancellationToken);
        await AssignUserOrganisationsAsync(db, userOrganisationAssignments, cancellationToken);
        await SeedVerificationAndAiVaultsAsync(db, cancellationToken);
        await SeedProjectsAndTenderingAsync(db, cancellationToken);
        await SeedActiveExecutionAndCommercialAsync(db, cancellationToken);
        await SeedFieldOpsAndProcurementAsync(db, cancellationToken);
        await SeedGovernanceAndNotificationsAsync(db, cancellationToken);

        logger?.LogInformation("Verified realistic BuildZync platform seed dataset in PostgreSQL.");
    }

    private static async Task SeedServiceCategoriesAsync(BuildZyncDbContext db, CancellationToken ct)
    {
        var existingCodes = (await db.Set<ServiceCategory>().Select(x => x.Code).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var items = new[]
        {
            new ServiceCategory { Id = "cat_residential", Code = "RESIDENTIAL", NameEn = "Residential", NameTa = "குடியிருப்பு", NameSi = "නේවාසික", IconName = "home", IsActive = true, DisplayOrder = 1 },
            new ServiceCategory { Id = "cat_eco_villas", Code = "ECO_VILLAS", NameEn = "Eco Villas", NameTa = "சுற்றுச்சூழல் வில்லா", NameSi = "පරිසර හිතකාමී විලා", IconName = "eco", IsActive = true, DisplayOrder = 2 },
            new ServiceCategory { Id = "cat_renovations", Code = "RENOVATIONS", NameEn = "Renovations", NameTa = "புதுப்பித்தல்", NameSi = "ප්‍රතිසංස්කරණ", IconName = "build", IsActive = true, DisplayOrder = 3 },
            new ServiceCategory { Id = "cat_commercial", Code = "COMMERCIAL", NameEn = "Commercial", NameTa = "வணிகம்", NameSi = "වාණිජ", IconName = "business", IsActive = true, DisplayOrder = 4 },
            new ServiceCategory { Id = "cat_steel_framing", Code = "STEEL_FRAMING", NameEn = "Steel Framing", NameTa = "எஃகு கட்டமைப்பு", NameSi = "වානේ රාමු", IconName = "architecture", IsActive = true, DisplayOrder = 5 }
        };

        var added = items.Where(i => !existingCodes.Contains(i.Code)).ToList();
        if (added.Count > 0)
        {
            db.Set<ServiceCategory>().AddRange(added);
            await db.SaveChangesAsync(ct);
        }
    }

    private static async Task<IReadOnlyDictionary<string, string>> SeedUsersAndExternalIdentitiesAsync(
        BuildZyncDbContext db,
        IContractorPasswordHasher passwordHasher,
        CancellationToken ct)
    {
        var existingIds = (await db.Users.Select(u => u.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var existingEmails = (await db.Users.Select(u => u.Email.ToLower()).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var credentialDigest = passwordHasher.HashPassword("BuildZync#Dev2026!");

        var users = new[]
        {
            new User
            {
                Id = "usr_adm_governance_01", FullName = "Nalin Wijesinghe", Email = "nalin.admin@buildzync.lk",
                Phone = "+94 11 268 4100", PasswordHash = credentialDigest, MustChangePassword = false,
                AccountCategory = AccountCategories.PlatformAdmin, AccountState = AccountStates.Active,
                Address = "BuildZync Operations HQ, Level 14, World Trade Center, Colombo 01",
                MfaEnabled = true, PreferredLocale = "en", TitleLabel = "Principal Governance Officer",
                RegisteredAt = BaseSeedTime.AddDays(-180), LastLoginAt = BaseSeedTime.AddDays(24), TokenVersion = 1
            },
            // Owners
            new User
            {
                Id = "usr_own_rohan_01", FullName = "Dr. Rohan Wickramasinghe", Email = "rohan.w@buildzync.lk",
                Phone = "+94 77 312 4890", AccountCategory = AccountCategories.ProjectOwner, AccountState = AccountStates.Active,
                Address = "42 Horton Place, Colombo 07", NicNumber = "197914501821", CidaOwnerId = "OWN-CMB-0142",
                PreferredLocale = "en", RegisteredAt = BaseSeedTime.AddDays(-140), LastLoginAt = BaseSeedTime.AddDays(25), TokenVersion = 1
            },
            new User
            {
                Id = "usr_own_charan_02", FullName = "Charan Perera", Email = "charan.perera@buildzync.lk",
                Phone = "+94 71 452 9012", AccountCategory = AccountCategories.ProjectOwner, AccountState = AccountStates.Active,
                Address = "18 Lakeview Crescent, Kurunegala", NicNumber = "198421003314",
                PreferredLocale = "si", RegisteredAt = BaseSeedTime.AddDays(-115), LastLoginAt = BaseSeedTime.AddDays(24), TokenVersion = 1
            },
            new User
            {
                Id = "usr_own_dilini_03", FullName = "Dilini Jayawardena", Email = "dilini.j@buildzync.lk",
                Phone = "+94 77 823 1140", AccountCategory = AccountCategories.ProjectOwner, AccountState = AccountStates.Active,
                Address = "105 Rajapihilla Mawatha, Kandy", NicNumber = "198856102944",
                PreferredLocale = "en", RegisteredAt = BaseSeedTime.AddDays(-110), LastLoginAt = BaseSeedTime.AddDays(23), TokenVersion = 1
            },
            new User
            {
                Id = "usr_own_tharindu_04", FullName = "Tharindu Silva", Email = "tharindu.silva@buildzync.lk",
                Phone = "+94 76 509 7781", AccountCategory = AccountCategories.ProjectOwner, AccountState = AccountStates.Active,
                Address = "29 Lighthouse Street, Galle Fort", NicNumber = "198204109822",
                PreferredLocale = "en", RegisteredAt = BaseSeedTime.AddDays(-95), LastLoginAt = BaseSeedTime.AddDays(22), TokenVersion = 1
            },
            new User
            {
                Id = "usr_own_malini_05", FullName = "Malini Fernando", Email = "malini.f@buildzync.lk",
                Phone = "+94 77 904 6123", AccountCategory = AccountCategories.ProjectOwner, AccountState = AccountStates.Active,
                Address = "64 Porutota Road, Negombo", NicNumber = "197661204109",
                PreferredLocale = "en", RegisteredAt = BaseSeedTime.AddDays(-80), LastLoginAt = BaseSeedTime.AddDays(21), TokenVersion = 1
            },
            new User
            {
                Id = "usr_own_kasun_06", FullName = "Kasun Rajapaksa", Email = "kasun.r@buildzync.lk",
                Phone = "+94 71 678 3320", AccountCategory = AccountCategories.ProjectOwner, AccountState = AccountStates.Active,
                Address = "112 High Level Road, Nugegoda", NicNumber = "199011205541",
                PreferredLocale = "ta", RegisteredAt = BaseSeedTime.AddDays(-65), LastLoginAt = BaseSeedTime.AddDays(20), TokenVersion = 1
            },
            // Contractor PMs
            new User
            {
                Id = "usr_pm_crest_01", FullName = "Kamal Perera", Email = "kamal@lankacrest.lk",
                Phone = "+94 11 258 9101", PasswordHash = credentialDigest, AccountCategory = AccountCategories.ContractorPm,
                AccountState = AccountStates.Active, OrganisationId = "org_lanka_crest_01", TitleLabel = "Director / Project Manager",
                PreferredLocale = "en", RegisteredAt = BaseSeedTime.AddDays(-165), LastLoginAt = BaseSeedTime.AddDays(25), TokenVersion = 1
            },
            new User
            {
                Id = "usr_pm_serendib_02", FullName = "Ruwan Bandara", Email = "ruwan@serendibvillas.lk",
                Phone = "+94 81 223 4455", PasswordHash = credentialDigest, AccountCategory = AccountCategories.ContractorPm,
                AccountState = AccountStates.Active, OrganisationId = "org_serendib_villas_02", TitleLabel = "Principal Architect & PM",
                PreferredLocale = "en", RegisteredAt = BaseSeedTime.AddDays(-155), LastLoginAt = BaseSeedTime.AddDays(24), TokenVersion = 1
            },
            new User
            {
                Id = "usr_pm_southern_03", FullName = "Anura De Silva", Email = "anura@southernheritage.lk",
                Phone = "+94 91 224 8810", PasswordHash = credentialDigest, AccountCategory = AccountCategories.ContractorPm,
                AccountState = AccountStates.Active, OrganisationId = "org_southern_heritage_03", TitleLabel = "Managing Contractor PM",
                PreferredLocale = "en", RegisteredAt = BaseSeedTime.AddDays(-150), LastLoginAt = BaseSeedTime.AddDays(23), TokenVersion = 1
            },
            new User
            {
                Id = "usr_pm_metro_04", FullName = "Dinesh Karunaratne", Email = "dinesh@metrosteel.lk",
                Phone = "+94 11 291 3340", PasswordHash = credentialDigest, AccountCategory = AccountCategories.ContractorPm,
                AccountState = AccountStates.Active, OrganisationId = "org_metro_steel_04", TitleLabel = "Chief Structural PM",
                PreferredLocale = "en", RegisteredAt = BaseSeedTime.AddDays(-145), LastLoginAt = BaseSeedTime.AddDays(23), TokenVersion = 1
            },
            new User
            {
                Id = "usr_pm_ceylon_05", FullName = "Nirosha Gunasekara", Email = "nirosha@ceylonsustainable.lk",
                Phone = "+94 31 227 5509", PasswordHash = credentialDigest, AccountCategory = AccountCategories.ContractorPm,
                AccountState = AccountStates.Active, OrganisationId = "org_ceylon_sustainable_05", TitleLabel = "Sustainable Build PM",
                PreferredLocale = "en", RegisteredAt = BaseSeedTime.AddDays(-135), LastLoginAt = BaseSeedTime.AddDays(22), TokenVersion = 1
            },
            new User
            {
                Id = "usr_pm_highland_06", FullName = "Pradeep Senanayake", Email = "pradeep@highlandstructures.lk",
                Phone = "+94 81 249 7011", PasswordHash = credentialDigest, AccountCategory = AccountCategories.ContractorPm,
                AccountState = AccountStates.Active, OrganisationId = "org_highland_structural_06", TitleLabel = "Chartered Civil PM",
                PreferredLocale = "en", RegisteredAt = BaseSeedTime.AddDays(-120), LastLoginAt = BaseSeedTime.AddDays(21), TokenVersion = 1
            },
            new User
            {
                Id = "usr_pm_jaffna_07", FullName = "Arjun Nadarajah", Email = "arjun@peninsulabuilders.lk",
                Phone = "+94 21 222 6190", PasswordHash = credentialDigest, AccountCategory = AccountCategories.ContractorPm,
                AccountState = AccountStates.Active, OrganisationId = "org_jaffna_peninsula_07", TitleLabel = "Operations Director",
                PreferredLocale = "ta", RegisteredAt = BaseSeedTime.AddDays(-35), LastLoginAt = BaseSeedTime.AddDays(20), TokenVersion = 1
            },
            new User
            {
                Id = "usr_pm_matara_08", FullName = "Sajith Wickrama", Email = "sajith@mataracoastal.lk",
                Phone = "+94 41 226 8801", PasswordHash = credentialDigest, AccountCategory = AccountCategories.ContractorPm,
                AccountState = AccountStates.Active, OrganisationId = "org_matara_coastal_08", TitleLabel = "Project Manager",
                PreferredLocale = "si", RegisteredAt = BaseSeedTime.AddDays(-25), LastLoginAt = BaseSeedTime.AddDays(19), TokenVersion = 1
            },
            new User
            {
                Id = "usr_pm_kurunegala_09", FullName = "Chaminda Herath", Email = "chaminda@wayambabuild.lk",
                Phone = "+94 37 222 1904", PasswordHash = credentialDigest, AccountCategory = AccountCategories.ContractorPm,
                AccountState = AccountStates.Active, OrganisationId = "org_wayamba_estates_09", TitleLabel = "Director",
                PreferredLocale = "si", RegisteredAt = BaseSeedTime.AddDays(-18), LastLoginAt = BaseSeedTime.AddDays(18), TokenVersion = 1
            },
            new User
            {
                Id = "usr_pm_flagged_10", FullName = "Lalith Kodituwakku", Email = "lalith@kandyciviltest.lk",
                Phone = "+94 81 238 0091", PasswordHash = credentialDigest, AccountCategory = AccountCategories.ContractorPm,
                AccountState = AccountStates.Suspended, OrganisationId = "org_kandy_suspended_10", TitleLabel = "Principal Contractor",
                PreferredLocale = "en", RegisteredAt = BaseSeedTime.AddDays(-90), TokenVersion = 1
            },
            // Site Supervisors
            new User
            {
                Id = "usr_sup_sunil_01", FullName = "Sunil Silva", Email = "sunil.sup@lankacrest.lk",
                Phone = "+94 77 411 2201", PasswordHash = credentialDigest, AccountCategory = AccountCategories.SiteSupervisor,
                AccountState = AccountStates.Active, OrganisationId = "org_lanka_crest_01", TitleLabel = "Senior Site Supervisor",
                PreferredLocale = "en", RegisteredAt = BaseSeedTime.AddDays(-130), LastLoginAt = BaseSeedTime.AddDays(25), TokenVersion = 1
            },
            new User
            {
                Id = "usr_sup_mahesh_02", FullName = "Mahesh Fernando", Email = "mahesh.eng@lankacrest.lk",
                Phone = "+94 71 802 3319", PasswordHash = credentialDigest, AccountCategory = AccountCategories.SiteSupervisor,
                AccountState = AccountStates.Active, OrganisationId = "org_lanka_crest_01", TitleLabel = "Site Civil Engineer",
                PreferredLocale = "en", RegisteredAt = BaseSeedTime.AddDays(-120), LastLoginAt = BaseSeedTime.AddDays(24), TokenVersion = 1
            },
            new User
            {
                Id = "usr_sup_kavinda_03", FullName = "Kavinda Ratnayake", Email = "kavinda.sup@serendibvillas.lk",
                Phone = "+94 76 914 7802", PasswordHash = credentialDigest, AccountCategory = AccountCategories.SiteSupervisor,
                AccountState = AccountStates.Active, OrganisationId = "org_serendib_villas_02", TitleLabel = "Site Supervisor",
                PreferredLocale = "si", RegisteredAt = BaseSeedTime.AddDays(-100), LastLoginAt = BaseSeedTime.AddDays(23), TokenVersion = 1
            },
            new User
            {
                Id = "usr_sup_nimal_04", FullName = "Nimal Mendis", Email = "nimal.sup@southernheritage.lk",
                Phone = "+94 77 209 6411", PasswordHash = credentialDigest, AccountCategory = AccountCategories.SiteSupervisor,
                AccountState = AccountStates.Active, OrganisationId = "org_southern_heritage_03", TitleLabel = "Heritage Restoration Supervisor",
                PreferredLocale = "en", RegisteredAt = BaseSeedTime.AddDays(-90), LastLoginAt = BaseSeedTime.AddDays(22), TokenVersion = 1
            }
        };

        var userOrganisationAssignments = users
            .Where(u => !string.IsNullOrWhiteSpace(u.OrganisationId))
            .ToDictionary(u => u.Id, u => u.OrganisationId!, StringComparer.Ordinal);

        var existingOrgIds = (await db.Organisations.Select(o => o.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

        var newUsers = users.Where(u => !existingIds.Contains(u.Id) && !existingEmails.Contains(u.Email.ToLower())).ToList();
        foreach (var newUser in newUsers)
        {
            if (newUser.OrganisationId is not null && !existingOrgIds.Contains(newUser.OrganisationId))
            {
                // Break the circular FK (users.organisation_id <-> organisations.owner_pm_user_id)
                // by inserting users before their unseeded organisations exist, then linking afterwards.
                newUser.OrganisationId = null;
            }
        }

        if (newUsers.Count > 0)
        {
            // Break circular FK (users.organisation_id -> organisations.id <-> organisations.owner_pm_user_id -> users.id):
            // insert users with OrganisationId = null first, then link organisations after SeedOrganisationsAndPortfoliosAsync.
            foreach (var user in newUsers)
            {
                user.OrganisationId = null;
            }

            db.Users.AddRange(newUsers);
            await db.SaveChangesAsync(ct);
        }

        // Seed external Google OIDC links for Owners & PMs
        var allUserIds = (await db.Users.Select(u => u.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var existingExtIds = (await db.Set<UserExternalIdentity>().Select(e => e.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var extSeeds = new[]
        {
            "usr_own_rohan_01", "usr_own_charan_02", "usr_own_dilini_03",
            "usr_own_tharindu_04", "usr_pm_crest_01", "usr_pm_serendib_02"
        }
        .Where(allUserIds.Contains)
        .Select(uid => new UserExternalIdentity
        {
            Id = "ext_" + uid,
            UserId = uid,
            ProviderCode = "google",
            Issuer = "https://accounts.google.com",
            Subject = "google-sub-" + uid,
            EmailAtLink = users.First(u => u.Id == uid).Email,
            EmailVerifiedAtLink = true,
            LinkMethod = "GoogleOidc",
            LinkedAt = BaseSeedTime.AddDays(-60)
        })
        .Where(e => !existingExtIds.Contains(e.Id))
        .ToList();

        if (extSeeds.Count > 0)
        {
            db.Set<UserExternalIdentity>().AddRange(extSeeds);
            await db.SaveChangesAsync(ct);
        }

        return userOrganisationAssignments;
    }

    private static async Task AssignUserOrganisationsAsync(
        BuildZyncDbContext db,
        IReadOnlyDictionary<string, string> userOrganisationAssignments,
        CancellationToken ct)
    {
        if (userOrganisationAssignments.Count == 0)
        {
            return;
        }

        var existingOrgIds = (await db.Organisations.Select(o => o.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var candidateUserIds = userOrganisationAssignments.Keys.ToList();
        var usersNeedingOrganisation = await db.Users
            .Where(u => candidateUserIds.Contains(u.Id) && u.OrganisationId == null)
            .ToListAsync(ct);

        var updated = false;
        foreach (var user in usersNeedingOrganisation)
        {
            if (userOrganisationAssignments.TryGetValue(user.Id, out var targetOrgId)
                && existingOrgIds.Contains(targetOrgId))
            {
                user.OrganisationId = targetOrgId;
                updated = true;
            }
        }

        if (updated)
        {
            await db.SaveChangesAsync(ct);
        }
    }

    private static async Task SeedOrganisationsAndPortfoliosAsync(BuildZyncDbContext db, CancellationToken ct)
    {
        var userIds = (await db.Users.Select(u => u.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var existingOrgIds = (await db.Organisations.Select(o => o.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

        var orgs = new[]
        {
            new Organisation
            {
                Id = "org_lanka_crest_01", OwnerPmUserId = "usr_pm_crest_01",
                LegalName = "Lanka Crest Builders (Pvt) Ltd", TradingName = "Lanka Crest Builders",
                BusinessRegNo = "PV 104829", CidaGrade = "C2", LocationSummary = "Colombo 07, Western Province",
                HeadOfficeAddress = "45 Ward Place, Colombo 07",
                ServiceCategories = ["Residential", "Commercial", "Renovations"],
                ServiceDistricts = ["Colombo", "Gampaha", "Kalutara", "Kurunegala"],
                ExperienceYears = 16, OnTimeRatePct = 96, RatingAvg = 4.90m, ReviewCount = 28, CompletedBuildsCount = 34,
                Bio = "CIDA C2 turnkey residential & boutique commercial contractor specializing in tropical modernism, Grade 30 structural concrete, and fixed-schedule delivery across Western Province.",
                ThumbnailUrl = "/assets/images/Project 4tos/2058710d-574f-48eb-b61c-d06277e5a9fe.webp",
                CoverImageUrl = "/assets/images/phase1/contractor_cover.png",
                VerificationState = "Verified", VerifiedScopeLabel = "CIDA C2 General Building", FeaturedOnLanding = true,
                VerificationExpiresAt = new DateOnly(2028, 12, 31), CreatedAt = BaseSeedTime.AddDays(-165)
            },
            new Organisation
            {
                Id = "org_serendib_villas_02", OwnerPmUserId = "usr_pm_serendib_02",
                LegalName = "Serendib Eco Villas & Design (Pvt) Ltd", TradingName = "Serendib Eco Villas",
                BusinessRegNo = "PV 88214", CidaGrade = "C3", LocationSummary = "Kandy, Central Province",
                HeadOfficeAddress = "18 Peradeniya Road, Kandy",
                ServiceCategories = ["Eco Villas", "Residential", "Renovations"],
                ServiceDistricts = ["Kandy", "Matale", "Nuwara Eliya", "Colombo"],
                ExperienceYears = 12, OnTimeRatePct = 94, RatingAvg = 4.80m, ReviewCount = 19, CompletedBuildsCount = 22,
                Bio = "Hill-country hillside piling, rainwater harvesting villas, exposed timber soffits, and thermally insulated tropical roofs.",
                ThumbnailUrl = "/assets/images/Project 4tos/524489aa-fd31-42cd-b7cf-21da04549d66.webp",
                CoverImageUrl = "/assets/images/phase1/contractor_cover.png",
                VerificationState = "Verified", VerifiedScopeLabel = "CIDA C3 Eco & Hill Country", FeaturedOnLanding = true,
                VerificationExpiresAt = new DateOnly(2028, 6, 30), CreatedAt = BaseSeedTime.AddDays(-155)
            },
            new Organisation
            {
                Id = "org_southern_heritage_03", OwnerPmUserId = "usr_pm_southern_03",
                LegalName = "Southern Heritage Constructions (Pvt) Ltd", TradingName = "Southern Heritage",
                BusinessRegNo = "PV 77490", CidaGrade = "C2", LocationSummary = "Galle, Southern Province",
                HeadOfficeAddress = "72 Wakwella Road, Galle",
                ServiceCategories = ["Renovations", "Eco Villas", "Residential"],
                ServiceDistricts = ["Galle", "Matara", "Hambantota", "Kalutara"],
                ExperienceYears = 19, OnTimeRatePct = 95, RatingAvg = 4.85m, ReviewCount = 24, CompletedBuildsCount = 31,
                Bio = "UNESCO-compliant Dutch colonial lime-plaster restoration, marine-grade stainless reinforcement, and coastal luxury residences.",
                ThumbnailUrl = "/assets/images/Project 4tos/d7150b31-311b-4bd7-90a2-d58c609403f2.webp",
                CoverImageUrl = "/assets/images/phase1/contractor_cover.png",
                VerificationState = "Verified", VerifiedScopeLabel = "CIDA C2 Coastal & Heritage", FeaturedOnLanding = true,
                VerificationExpiresAt = new DateOnly(2028, 9, 15), CreatedAt = BaseSeedTime.AddDays(-150)
            },
            new Organisation
            {
                Id = "org_metro_steel_04", OwnerPmUserId = "usr_pm_metro_04",
                LegalName = "Metro Steel & Concrete Engineers (Pvt) Ltd", TradingName = "Metro Steel & Concrete",
                BusinessRegNo = "PV 51208", CidaGrade = "C1", LocationSummary = "Wattala, Gampaha",
                HeadOfficeAddress = "210 Negombo Road, Wattala",
                ServiceCategories = ["Commercial", "Steel Framing", "Residential"],
                ServiceDistricts = ["Colombo", "Gampaha", "Negombo", "Kurunegala", "Kandy"],
                ExperienceYears = 21, OnTimeRatePct = 97, RatingAvg = 4.92m, ReviewCount = 33, CompletedBuildsCount = 48,
                Bio = "Heavy steel portal frames, multi-storey RC commercial complexes, and fast-track mixed-use structures certified to BS EN standards.",
                ThumbnailUrl = "/assets/images/Project 4tos/2058710d-574f-48eb-b61c-d06277e5a9fe.webp",
                CoverImageUrl = "/assets/images/phase1/contractor_cover.png",
                VerificationState = "Verified", VerifiedScopeLabel = "CIDA C1 Structural & Commercial", FeaturedOnLanding = true,
                VerificationExpiresAt = new DateOnly(2029, 3, 31), CreatedAt = BaseSeedTime.AddDays(-145)
            },
            new Organisation
            {
                Id = "org_ceylon_sustainable_05", OwnerPmUserId = "usr_pm_ceylon_05",
                LegalName = "Ceylon Sustainable Homes (Pvt) Ltd", TradingName = "Ceylon Sustainable Homes",
                BusinessRegNo = "PV 93115", CidaGrade = "C4", LocationSummary = "Negombo, Western Province",
                HeadOfficeAddress = "33 Lewis Place, Negombo",
                ServiceCategories = ["Eco Villas", "Residential"],
                ServiceDistricts = ["Negombo", "Gampaha", "Colombo", "Puttalam"],
                ExperienceYears = 9, OnTimeRatePct = 92, RatingAvg = 4.70m, ReviewCount = 14, CompletedBuildsCount = 17,
                Bio = "Solar-ready coastal bungalows, passive cooling courtyards, and transparent fixed-BOQ residential contracting.",
                ThumbnailUrl = "/assets/images/Project 4tos/524489aa-fd31-42cd-b7cf-21da04549d66.webp",
                CoverImageUrl = "/assets/images/phase1/contractor_cover.png",
                VerificationState = "Verified", VerifiedScopeLabel = "CIDA C4 Green Homes", FeaturedOnLanding = true,
                VerificationExpiresAt = new DateOnly(2027, 11, 30), CreatedAt = BaseSeedTime.AddDays(-135)
            },
            new Organisation
            {
                Id = "org_highland_structural_06", OwnerPmUserId = "usr_pm_highland_06",
                LegalName = "Highland Structural Works (Pvt) Ltd", TradingName = "Highland Structural",
                BusinessRegNo = "PV 64012", CidaGrade = "C3", LocationSummary = "Peradeniya, Kandy",
                HeadOfficeAddress = "90 Galaha Road, Peradeniya",
                ServiceCategories = ["Residential", "Steel Framing", "Renovations"],
                ServiceDistricts = ["Kandy", "Nuwara Eliya", "Kurunegala", "Kegalle"],
                ExperienceYears = 14, OnTimeRatePct = 91, RatingAvg = 4.75m, ReviewCount = 16, CompletedBuildsCount = 20,
                Bio = "Soil-stabilized retaining walls, cantilevered steel hillside decks, and residential annexes in Central Sri Lanka.",
                ThumbnailUrl = "/assets/images/Project 4tos/d7150b31-311b-4bd7-90a2-d58c609403f2.webp",
                CoverImageUrl = "/assets/images/phase1/contractor_cover.png",
                VerificationState = "Verified", VerifiedScopeLabel = "CIDA C3 Structural Works", FeaturedOnLanding = true,
                VerificationExpiresAt = new DateOnly(2028, 4, 30), CreatedAt = BaseSeedTime.AddDays(-120)
            },
            new Organisation
            {
                Id = "org_jaffna_peninsula_07", OwnerPmUserId = "usr_pm_jaffna_07",
                LegalName = "Jaffna Peninsula Civil Builders (Pvt) Ltd", TradingName = "Peninsula Civil",
                BusinessRegNo = "PV 119204", CidaGrade = "C3", LocationSummary = "Jaffna, Northern Province",
                HeadOfficeAddress = "56 Hospital Road, Jaffna",
                ServiceCategories = ["Residential", "Commercial"],
                ServiceDistricts = ["Jaffna", "Kilinochchi", "Vavuniya"],
                ExperienceYears = 10, OnTimeRatePct = 90, RatingAvg = 4.60m, ReviewCount = 8, CompletedBuildsCount = 11,
                Bio = "Northern Province limestone masonry, concrete frame residences, and institutional expansions.",
                ThumbnailUrl = "/assets/images/phase1/contractor_cover.png", CoverImageUrl = "/assets/images/phase1/contractor_cover.png",
                VerificationState = "InReview", CreatedAt = BaseSeedTime.AddDays(-35)
            },
            new Organisation
            {
                Id = "org_matara_coastal_08", OwnerPmUserId = "usr_pm_matara_08",
                LegalName = "Matara Coastal Builders (Pvt) Ltd", TradingName = "Matara Coastal",
                BusinessRegNo = "PV 124501", CidaGrade = "C4", LocationSummary = "Matara, Southern Province",
                HeadOfficeAddress = "14 Anagarika Dharmapala Mw, Matara",
                ServiceCategories = ["Eco Villas", "Renovations"],
                ServiceDistricts = ["Matara", "Galle", "Tangalle"],
                ExperienceYears = 7, OnTimeRatePct = 88, RatingAvg = 4.45m, ReviewCount = 6, CompletedBuildsCount = 9,
                Bio = "Surf-side villas and guesthouse renovations across the southern belt.",
                ThumbnailUrl = "/assets/images/phase1/contractor_cover.png", CoverImageUrl = "/assets/images/phase1/contractor_cover.png",
                VerificationState = "ClarificationRequired", CreatedAt = BaseSeedTime.AddDays(-25)
            },
            new Organisation
            {
                Id = "org_wayamba_estates_09", OwnerPmUserId = "usr_pm_kurunegala_09",
                LegalName = "Wayamba Modern Estates (Pvt) Ltd", TradingName = "Wayamba Estates",
                BusinessRegNo = "PV 130881", CidaGrade = "C5", LocationSummary = "Kurunegala, North Western Province",
                HeadOfficeAddress = "88 Colombo Road, Kurunegala",
                ServiceCategories = ["Residential"],
                ServiceDistricts = ["Kurunegala", "Puttalam"],
                ExperienceYears = 5, OnTimeRatePct = 87, RatingAvg = 4.40m, ReviewCount = 4, CompletedBuildsCount = 6,
                Bio = "Single & two-storey modern family homes in Kurunegala District.",
                ThumbnailUrl = "/assets/images/phase1/contractor_cover.png", CoverImageUrl = "/assets/images/phase1/contractor_cover.png",
                VerificationState = "Pending", CreatedAt = BaseSeedTime.AddDays(-18)
            },
            new Organisation
            {
                Id = "org_kandy_suspended_10", OwnerPmUserId = "usr_pm_flagged_10",
                LegalName = "Hillside Legacy Builders Ltd", TradingName = "Hillside Legacy",
                BusinessRegNo = "PV 40119", CidaGrade = "C4", LocationSummary = "Kandy, Central Province",
                HeadOfficeAddress = "312 Katugastota Road, Kandy",
                ServiceCategories = ["Renovations"],
                ServiceDistricts = ["Kandy"],
                ExperienceYears = 8, VerificationState = "Suspended", CreatedAt = BaseSeedTime.AddDays(-90)
            }
        }
        .Where(o => userIds.Contains(o.OwnerPmUserId) && !existingOrgIds.Contains(o.Id))
        .ToList();

        if (orgs.Count > 0)
        {
            db.Organisations.AddRange(orgs);
            await db.SaveChangesAsync(ct);
        }

        var allOrgIds = (await db.Organisations.Select(o => o.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var userOrgMap = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["usr_pm_crest_01"] = "org_lanka_crest_01",
            ["usr_sup_sunil_01"] = "org_lanka_crest_01",
            ["usr_sup_mahesh_02"] = "org_lanka_crest_01",
            ["usr_pm_serendib_02"] = "org_serendib_villas_02",
            ["usr_sup_kavinda_03"] = "org_serendib_villas_02",
            ["usr_pm_southern_03"] = "org_southern_heritage_03",
            ["usr_sup_nimal_04"] = "org_southern_heritage_03",
            ["usr_pm_metro_04"] = "org_metro_steel_04",
            ["usr_pm_ceylon_05"] = "org_ceylon_sustainable_05",
            ["usr_pm_highland_06"] = "org_highland_structural_06",
            ["usr_pm_jaffna_07"] = "org_jaffna_peninsula_07",
            ["usr_pm_matara_08"] = "org_matara_coastal_08",
            ["usr_pm_kurunegala_09"] = "org_wayamba_estates_09",
            ["usr_pm_flagged_10"] = "org_kandy_suspended_10"
        };
        var unlinkedUsers = await db.Users
            .Where(u => userOrgMap.Keys.Contains(u.Id) && u.OrganisationId == null)
            .ToListAsync(ct);
        var attachedUsers = false;
        foreach (var user in unlinkedUsers)
        {
            if (userOrgMap.TryGetValue(user.Id, out var targetOrgId) && allOrgIds.Contains(targetOrgId))
            {
                user.OrganisationId = targetOrgId;
                attachedUsers = true;
            }
        }
        if (attachedUsers)
        {
            await db.SaveChangesAsync(ct);
        }
        var existingMemIds = (await db.Set<OrganisationMembership>().Select(m => m.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var memberships = new[]
        {
            ("mem_crest_pm", "org_lanka_crest_01", "usr_pm_crest_01", "ContractorPm"),
            ("mem_crest_sup1", "org_lanka_crest_01", "usr_sup_sunil_01", "SiteSupervisor"),
            ("mem_crest_sup2", "org_lanka_crest_01", "usr_sup_mahesh_02", "SiteSupervisor"),
            ("mem_serendib_pm", "org_serendib_villas_02", "usr_pm_serendib_02", "ContractorPm"),
            ("mem_serendib_sup", "org_serendib_villas_02", "usr_sup_kavinda_03", "SiteSupervisor"),
            ("mem_southern_pm", "org_southern_heritage_03", "usr_pm_southern_03", "ContractorPm"),
            ("mem_southern_sup", "org_southern_heritage_03", "usr_sup_nimal_04", "SiteSupervisor"),
            ("mem_metro_pm", "org_metro_steel_04", "usr_pm_metro_04", "ContractorPm"),
            ("mem_ceylon_pm", "org_ceylon_sustainable_05", "usr_pm_ceylon_05", "ContractorPm"),
            ("mem_highland_pm", "org_highland_structural_06", "usr_pm_highland_06", "ContractorPm"),
            ("mem_jaffna_pm", "org_jaffna_peninsula_07", "usr_pm_jaffna_07", "ContractorPm"),
            ("mem_matara_pm", "org_matara_coastal_08", "usr_pm_matara_08", "ContractorPm"),
            ("mem_wayamba_pm", "org_wayamba_estates_09", "usr_pm_kurunegala_09", "ContractorPm")
        }
        .Where(x => allOrgIds.Contains(x.Item2) && userIds.Contains(x.Item3) && !existingMemIds.Contains(x.Item1))
        .Select(x => new OrganisationMembership
        {
            Id = x.Item1, OrgId = x.Item2, UserId = x.Item3, MembershipRole = x.Item4,
            Status = "Active", JoinedAt = BaseSeedTime.AddDays(-90), CreatedAt = BaseSeedTime.AddDays(-90)
        })
        .ToList();

        if (memberships.Count > 0)
        {
            db.Set<OrganisationMembership>().AddRange(memberships);
            await db.SaveChangesAsync(ct);
        }

        // Portfolio items for public discovery & contractor company profile
        var existingPortIds = (await db.Set<OrganisationPortfolioItem>().Select(p => p.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var portfolio = new[]
        {
            new OrganisationPortfolioItem { Id = "port_crest_01", OrgId = "org_lanka_crest_01", Title = "Cinnamon Gardens Courtyard Residence", Category = "Residential", CompletionYear = "2025", SizeDescription = "4,200 sq.ft • Colombo 07", ImageUrl = "/assets/images/Project 4tos/2058710d-574f-48eb-b61c-d06277e5a9fe.webp", Description = "Two-storey architectural courtyard home with fair-faced concrete fins and double-glazed timber louvers." },
            new OrganisationPortfolioItem { Id = "port_crest_02", OrgId = "org_lanka_crest_01", Title = "Nawala Corporate Atelier", Category = "Commercial", CompletionYear = "2024", SizeDescription = "7,800 sq.ft • Nawala", ImageUrl = "/assets/images/Project 4tos/524489aa-fd31-42cd-b7cf-21da04549d66.webp", Description = "Three-level structural steel & concrete office complex delivered 3 weeks ahead of baseline schedule." },
            new OrganisationPortfolioItem { Id = "port_serendib_01", OrgId = "org_serendib_villas_02", Title = "Hanthana Mist Eco Sanctuary", Category = "Eco Villas", CompletionYear = "2025", SizeDescription = "3,100 sq.ft • Kandy", ImageUrl = "/assets/images/Project 4tos/524489aa-fd31-42cd-b7cf-21da04549d66.webp", Description = "Sloped-terrain villa anchored on micro-piles with 18,000L rainwater harvesting cistern." },
            new OrganisationPortfolioItem { Id = "port_serendib_02", OrgId = "org_serendib_villas_02", Title = "Victoria Reservoir Retreat", Category = "Residential", CompletionYear = "2024", SizeDescription = "2,900 sq.ft • Digana", ImageUrl = "/assets/images/Project 4tos/d7150b31-311b-4bd7-90a2-d58c609403f2.webp", Description = "Exposed Burmese teak trusses and passive cross-ventilated living pavilions." },
            new OrganisationPortfolioItem { Id = "port_southern_01", OrgId = "org_southern_heritage_03", Title = "Pedlar Street Bastion Townhouse", Category = "Renovations", CompletionYear = "2025", SizeDescription = "3,450 sq.ft • Galle Fort", ImageUrl = "/assets/images/Project 4tos/d7150b31-311b-4bd7-90a2-d58c609403f2.webp", Description = "Full structural underpinning, traditional coral-lime plastering, and period courtyard restoration." },
            new OrganisationPortfolioItem { Id = "port_metro_01", OrgId = "org_metro_steel_04", Title = "Peliyagoda Logistics & Showroom Hub", Category = "Steel Framing", CompletionYear = "2025", SizeDescription = "14,500 sq.ft • Gampaha", ImageUrl = "/assets/images/Project 4tos/2058710d-574f-48eb-b61c-d06277e5a9fe.webp", Description = "28m clear-span PEB portal frame warehouse with office mezzanine." },
            new OrganisationPortfolioItem { Id = "port_ceylon_01", OrgId = "org_ceylon_sustainable_05", Title = "Negombo Breeze Net-Zero Bungalow", Category = "Eco Villas", CompletionYear = "2025", SizeDescription = "2,400 sq.ft • Negombo", ImageUrl = "/assets/images/Project 4tos/524489aa-fd31-42cd-b7cf-21da04549d66.webp", Description = "Salt-resistant exterior renders, 10kW hybrid solar integration, and natural cross-breeze orientation." },
            new OrganisationPortfolioItem { Id = "port_highland_01", OrgId = "org_highland_structural_06", Title = "Peradeniya Ridge Steel-Deck Home", Category = "Steel Framing", CompletionYear = "2024", SizeDescription = "2,750 sq.ft • Peradeniya", ImageUrl = "/assets/images/Project 4tos/d7150b31-311b-4bd7-90a2-d58c609403f2.webp", Description = "Cantilevered I-beam valley veranda engineered for steep Kandyan gradient." }
        }
        .Where(p => allOrgIds.Contains(p.OrgId) && !existingPortIds.Contains(p.Id))
        .ToList();

        if (portfolio.Count > 0)
        {
            db.Set<OrganisationPortfolioItem>().AddRange(portfolio);
            await db.SaveChangesAsync(ct);
        }

        // Saved contractors for Owners
        var existingSavedIds = (await db.Set<OwnerSavedContractor>().Select(s => s.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var savedSeeds = new[]
        {
            new OwnerSavedContractor { Id = "sav_rohan_crest", OwnerUserId = "usr_own_rohan_01", OrgId = "org_lanka_crest_01", SavedAt = BaseSeedTime.AddDays(-20) },
            new OwnerSavedContractor { Id = "sav_rohan_metro", OwnerUserId = "usr_own_rohan_01", OrgId = "org_metro_steel_04", SavedAt = BaseSeedTime.AddDays(-18) },
            new OwnerSavedContractor { Id = "sav_dilini_serendib", OwnerUserId = "usr_own_dilini_03", OrgId = "org_serendib_villas_02", SavedAt = BaseSeedTime.AddDays(-15) }
        }
        .Where(s => userIds.Contains(s.OwnerUserId) && allOrgIds.Contains(s.OrgId) && !existingSavedIds.Contains(s.Id))
        .ToList();

        if (savedSeeds.Count > 0)
        {
            db.Set<OwnerSavedContractor>().AddRange(savedSeeds);
            await db.SaveChangesAsync(ct);
        }
    }

    private static async Task SeedVerificationAndAiVaultsAsync(BuildZyncDbContext db, CancellationToken ct)
    {
        var orgIds = (await db.Organisations.Select(o => o.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var userIds = (await db.Users.Select(u => u.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var existingVerIds = (await db.Set<VerificationRequest>().Select(v => v.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

        var verRequests = new[]
        {
            new VerificationRequest
            {
                Id = "ver_req_crest_01", OrgId = "org_lanka_crest_01", SubmittedByUserId = "usr_pm_crest_01",
                CidaCertificateFileUrl = "/v1/files/ver_crest_cida_c2.pdf", BrnDocumentUrl = "/v1/files/ver_crest_br_pv104829.pdf",
                TaxClearanceUrl = "/v1/files/ver_crest_ird_clearance.pdf", Status = "Verified",
                AssignedAdminUserId = userIds.Contains("usr_adm_governance_01") ? "usr_adm_governance_01" : null,
                ChecklistState = """{"cidaGradeValid":true,"businessRegMatched":true,"taxClearanceVerified":true,"directorsConfirmed":true}""",
                ReviewedAt = BaseSeedTime.AddDays(-150), CreatedAt = BaseSeedTime.AddDays(-160)
            },
            new VerificationRequest
            {
                Id = "ver_req_serendib_02", OrgId = "org_serendib_villas_02", SubmittedByUserId = "usr_pm_serendib_02",
                CidaCertificateFileUrl = "/v1/files/ver_serendib_cida_c3.pdf", BrnDocumentUrl = "/v1/files/ver_serendib_br.pdf",
                TaxClearanceUrl = "/v1/files/ver_serendib_tax.pdf", Status = "Verified",
                AssignedAdminUserId = userIds.Contains("usr_adm_governance_01") ? "usr_adm_governance_01" : null,
                ChecklistState = """{"cidaGradeValid":true,"businessRegMatched":true,"taxClearanceVerified":true,"directorsConfirmed":true}""",
                ReviewedAt = BaseSeedTime.AddDays(-140), CreatedAt = BaseSeedTime.AddDays(-150)
            },
            new VerificationRequest
            {
                Id = "ver_req_jaffna_07", OrgId = "org_jaffna_peninsula_07", SubmittedByUserId = "usr_pm_jaffna_07",
                CidaCertificateFileUrl = "/v1/files/ver_jaffna_cida_c3.pdf", BrnDocumentUrl = "/v1/files/ver_jaffna_br_pv119204.pdf",
                TaxClearanceUrl = "/v1/files/ver_jaffna_tax.pdf", Status = "InReview",
                AssignedAdminUserId = userIds.Contains("usr_adm_governance_01") ? "usr_adm_governance_01" : null,
                ChecklistState = """{"cidaGradeValid":true,"businessRegMatched":true,"taxClearanceVerified":false,"directorsConfirmed":true}""",
                CreatedAt = BaseSeedTime.AddDays(-6)
            },
            new VerificationRequest
            {
                Id = "ver_req_matara_08", OrgId = "org_matara_coastal_08", SubmittedByUserId = "usr_pm_matara_08",
                CidaCertificateFileUrl = "/v1/files/ver_matara_cida_c4.pdf", BrnDocumentUrl = "/v1/files/ver_matara_br_pv124501.pdf",
                Status = "ClarificationRequired",
                AssignedAdminUserId = userIds.Contains("usr_adm_governance_01") ? "usr_adm_governance_01" : null,
                ChecklistState = """{"cidaGradeValid":false,"businessRegMatched":true,"taxClearanceVerified":false,"directorsConfirmed":true}""",
                RejectionRationale = "Uploaded CIDA C4 renewal receipt is faded; please upload the 2026 stamped CIDA certificate.",
                ReviewedAt = BaseSeedTime.AddDays(-3), CreatedAt = BaseSeedTime.AddDays(-10)
            },
            new VerificationRequest
            {
                Id = "ver_req_kurunegala_09", OrgId = "org_wayamba_estates_09", SubmittedByUserId = "usr_pm_kurunegala_09",
                CidaCertificateFileUrl = "/v1/files/ver_wayamba_cida_c5.pdf", BrnDocumentUrl = "/v1/files/ver_wayamba_br_pv130881.pdf",
                Status = "Pending",
                ChecklistState = """{"cidaGradeValid":false,"businessRegMatched":false,"taxClearanceVerified":false,"directorsConfirmed":false}""",
                CreatedAt = BaseSeedTime.AddDays(-1)
            }
        }
        .Where(v => orgIds.Contains(v.OrgId) && userIds.Contains(v.SubmittedByUserId) && !existingVerIds.Contains(v.Id))
        .ToList();

        if (verRequests.Count > 0)
        {
            db.Set<VerificationRequest>().AddRange(verRequests);
            await db.SaveChangesAsync(ct);
        }

        // Verification Decision History
        var existingHistIds = (await db.Set<VerificationDecisionHistory>().Select(h => h.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        if (userIds.Contains("usr_adm_governance_01") && !existingHistIds.Contains("vdh_crest_01"))
        {
            db.Set<VerificationDecisionHistory>().AddRange(
                new VerificationDecisionHistory { Id = "vdh_crest_01", VerificationRequestId = "ver_req_crest_01", OrgId = "org_lanka_crest_01", ActorAdminUserId = "usr_adm_governance_01", PriorState = "InReview", ResultState = "Verified", Reason = "All CIDA C2 and ROC documents verified cleanly.", DecidedAt = BaseSeedTime.AddDays(-150) },
                new VerificationDecisionHistory { Id = "vdh_matara_02", VerificationRequestId = "ver_req_matara_08", OrgId = "org_matara_coastal_08", ActorAdminUserId = "usr_adm_governance_01", PriorState = "InReview", ResultState = "ClarificationRequired", Reason = "Requested legible 2026 stamped CIDA renewal certificate.", DecidedAt = BaseSeedTime.AddDays(-3) }
            );
            await db.SaveChangesAsync(ct);
        }

        // Company AI Vaults & Knowledge Docs
        var existingVaultIds = (await db.Set<CompanyAiVault>().Select(v => v.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var vaults = new[]
        {
            new CompanyAiVault { Id = "vault_crest_01", OrgId = "org_lanka_crest_01", VaultName = "Lanka Crest Engineering & BOQ Vault", Status = "Active", EmbeddingModel = "text-embedding-004", ChunkingStrategy = "FixedToken512", TokenBudgetMonthly = 2500000, TokensConsumedCurrentMonth = 184200, CreatedAt = BaseSeedTime.AddDays(-120), UpdatedAt = BaseSeedTime.AddDays(22) },
            new CompanyAiVault { Id = "vault_serendib_02", OrgId = "org_serendib_villas_02", VaultName = "Serendib Hill-Country Rates & Specs", Status = "Active", EmbeddingModel = "text-embedding-004", ChunkingStrategy = "FixedToken512", TokenBudgetMonthly = 1500000, TokensConsumedCurrentMonth = 72400, CreatedAt = BaseSeedTime.AddDays(-100), UpdatedAt = BaseSeedTime.AddDays(19) }
        }
        .Where(v => orgIds.Contains(v.OrgId) && !existingVaultIds.Contains(v.Id))
        .ToList();

        if (vaults.Count > 0)
        {
            db.Set<CompanyAiVault>().AddRange(vaults);
            await db.SaveChangesAsync(ct);
        }

        var allVaultIds = (await db.Set<CompanyAiVault>().Select(v => v.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var existingDocIds = (await db.Set<CompanyAiKnowledgeDoc>().Select(d => d.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var docs = new[]
        {
            new CompanyAiKnowledgeDoc { Id = "kdoc_crest_01", VaultId = "vault_crest_01", OrgId = "org_lanka_crest_01", DocumentTitle = "Master Supplier Rebate Schedule 2026 (Lanwa Steel & Tokyo Cement)", FileUrl = "/v1/files/kdoc_crest_rates.pdf", FileSizeBytes = 1482900, MimeType = "application/pdf", DocType = "SupplierRateCard", Status = "Indexed", ChunkCount = 24, UploadedByUserId = "usr_pm_crest_01", CreatedAt = BaseSeedTime.AddDays(-45) },
            new CompanyAiKnowledgeDoc { Id = "kdoc_crest_02", VaultId = "vault_crest_01", OrgId = "org_lanka_crest_01", DocumentTitle = "Western Province Residential BOQ Unit Actuals (2024–2026)", FileUrl = "/v1/files/kdoc_crest_boq.xlsx", FileSizeBytes = 2914000, MimeType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", DocType = "PastBOQ", Status = "Indexed", ChunkCount = 41, UploadedByUserId = "usr_pm_crest_01", CreatedAt = BaseSeedTime.AddDays(-30) },
            new CompanyAiKnowledgeDoc { Id = "kdoc_crest_03", VaultId = "vault_crest_01", OrgId = "org_lanka_crest_01", DocumentTitle = "QA Concrete Cube & Waterproofing Flood Test SOP", FileUrl = "/v1/files/kdoc_crest_qa_sop.pdf", FileSizeBytes = 945120, MimeType = "application/pdf", DocType = "CompanySOP", Status = "Indexed", ChunkCount = 16, UploadedByUserId = "usr_pm_crest_01", CreatedAt = BaseSeedTime.AddDays(-18) },
            new CompanyAiKnowledgeDoc { Id = "kdoc_serendib_01", VaultId = "vault_serendib_02", OrgId = "org_serendib_villas_02", DocumentTitle = "Kandyan Slope Micro-Piling & Retaining Wall Cost Guide", FileUrl = "/v1/files/kdoc_serendib_slope.pdf", FileSizeBytes = 1820400, MimeType = "application/pdf", DocType = "PastBOQ", Status = "Indexed", ChunkCount = 29, UploadedByUserId = "usr_pm_serendib_02", CreatedAt = BaseSeedTime.AddDays(-25) }
        }
        .Where(d => allVaultIds.Contains(d.VaultId) && userIds.Contains(d.UploadedByUserId) && !existingDocIds.Contains(d.Id))
        .ToList();

        if (docs.Count > 0)
        {
            db.Set<CompanyAiKnowledgeDoc>().AddRange(docs);
            await db.SaveChangesAsync(ct);
        }
    }

    private static async Task SeedProjectsAndTenderingAsync(BuildZyncDbContext db, CancellationToken ct)
    {
        var userIds = (await db.Users.Select(u => u.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var orgIds = (await db.Organisations.Select(o => o.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var existingProjIds = (await db.Projects.Select(p => p.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var existingCodes = (await db.Projects.Select(p => p.ProjectCode).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var projects = new[]
        {
            // Drafts
            new Project { Id = "proj_draft_colombo05", OwnerUserId = "usr_own_rohan_01", Title = "Kirulapone Garden Pavilion Extension", ProjectCode = "BZ-26-DRF01", ProjectType = "Renovations", Location = "No. 14 Kirulapone Avenue, Colombo 05", District = "Colombo", RequestedHandoverMonths = 6, CurrentPhase = "Draft", BaselineBudgetMinorUnits = 950000000L, Status = "DRAFT", DraftReadinessPct = 65, IsPrivateTender = false, CreatedAt = BaseSeedTime.AddDays(-8), UpdatedAt = BaseSeedTime.AddDays(22) },
            new Project { Id = "proj_draft_kandy_tea", OwnerUserId = "usr_own_dilini_03", Title = "Ampitiya Tea View Eco Cottage", ProjectCode = "BZ-26-DRF02", ProjectType = "Eco Villas", Location = "Estate Lot 8, Ampitiya, Kandy", District = "Kandy", RequestedHandoverMonths = 9, CurrentPhase = "Draft", BaselineBudgetMinorUnits = 1620000000L, Status = "DRAFT", DraftReadinessPct = 80, IsPrivateTender = false, CreatedAt = BaseSeedTime.AddDays(-5), UpdatedAt = BaseSeedTime.AddDays(23) },
            new Project { Id = "proj_draft_gampaha_annex", OwnerUserId = "usr_own_malini_05", Title = "Kadawatha Corner Commercial Annex", ProjectCode = "BZ-26-DRF03", ProjectType = "Commercial", Location = "Kandy Road Junction, Kadawatha", District = "Gampaha", RequestedHandoverMonths = 10, CurrentPhase = "Draft", BaselineBudgetMinorUnits = 2150000000L, Status = "DRAFT", DraftReadinessPct = 45, IsPrivateTender = false, CreatedAt = BaseSeedTime.AddDays(-2), UpdatedAt = BaseSeedTime.AddDays(24) },

            // Open / Private Tenders
            new Project { Id = "proj_tender_peradeniya", OwnerUserId = "usr_own_rohan_01", Title = "Peradeniya Luxury Annex", ProjectCode = "BZ-26-TND01", ProjectType = "Residential", Location = "No. 42 Peradeniya Circular Road, Kandy", District = "Kandy", StartDate = new DateOnly(2027, 1, 10), ExpectedCompletionDate = new DateOnly(2027, 7, 30), RequestedHandoverMonths = 7, CurrentPhase = "Tendering", BaselineBudgetMinorUnits = 1120000000L, Status = "TENDER", DraftReadinessPct = 100, IsPrivateTender = true, CreatedAt = BaseSeedTime.AddDays(-12), UpdatedAt = BaseSeedTime.AddDays(24) },
            new Project { Id = "proj_tender_lakeside", OwnerUserId = "usr_own_charan_02", Title = "Lakeside Courtyard Villa", ProjectCode = "BZ-26-TND02", ProjectType = "Eco Villas", Location = "No. 18 Lakeview Crescent, Kurunegala", District = "Kurunegala", StartDate = new DateOnly(2026, 12, 15), ExpectedCompletionDate = new DateOnly(2027, 8, 30), RequestedHandoverMonths = 8, CurrentPhase = "TenderEvaluation", BaselineBudgetMinorUnits = 1850000000L, Status = "TENDER", DraftReadinessPct = 100, IsPrivateTender = true, CreatedAt = BaseSeedTime.AddDays(-18), UpdatedAt = BaseSeedTime.AddDays(25) },
            new Project { Id = "proj_tender_nugegoda_plaza", OwnerUserId = "usr_own_kasun_06", Title = "Nugegoda Commercial Boutique Suites", ProjectCode = "BZ-26-TND03", ProjectType = "Commercial", Location = "112 High Level Road, Nugegoda", District = "Colombo", StartDate = new DateOnly(2027, 2, 1), ExpectedCompletionDate = new DateOnly(2027, 11, 30), RequestedHandoverMonths = 10, CurrentPhase = "Tendering", BaselineBudgetMinorUnits = 3800000000L, Status = "TENDER", DraftReadinessPct = 100, IsPrivateTender = true, CreatedAt = BaseSeedTime.AddDays(-10), UpdatedAt = BaseSeedTime.AddDays(25) },

            // Pending Agreement Activation
            new Project { Id = "proj_agree_bentota_villa", OwnerUserId = "usr_own_tharindu_04", AwardedContractorOrgId = "org_southern_heritage_03", Title = "Bentota Riverfront Retreat", ProjectCode = "BZ-26-AGR01", ProjectType = "Eco Villas", Location = "River Bank Road, Bentota", District = "Galle", StartDate = new DateOnly(2026, 12, 15), ExpectedCompletionDate = new DateOnly(2027, 8, 15), RequestedHandoverMonths = 8, CurrentPhase = "Agreement", BaselineBudgetMinorUnits = 2650000000L, ApprovedContractMinorUnits = 2580000000L, Status = "AGREEMENT_PENDING", DraftReadinessPct = 100, IsPrivateTender = true, CreatedAt = BaseSeedTime.AddDays(-25), UpdatedAt = BaseSeedTime.AddDays(25) },

            // Active Execution Projects
            new Project { Id = "proj_active_colombo_horizon", OwnerUserId = "usr_own_rohan_01", AwardedContractorOrgId = "org_lanka_crest_01", Title = "Colombo Horizon Luxury Residence", ProjectCode = "BZ-26-ACT01", ProjectType = "Residential", Location = "28 Barnes Place, Colombo 07", District = "Colombo", StartDate = new DateOnly(2026, 8, 1), ExpectedCompletionDate = new DateOnly(2027, 4, 30), RequestedHandoverMonths = 9, CurrentPhase = "Superstructure", BaselineBudgetMinorUnits = 4450000000L, ApprovedContractMinorUnits = 4500000000L, TotalPaidMinorUnits = 1575000000L, Status = "ACTIVE", DraftReadinessPct = 100, IsPrivateTender = true, CreatedAt = BaseSeedTime.AddDays(-120), UpdatedAt = BaseSeedTime.AddDays(25) },
            new Project { Id = "proj_active_kandy_hillside", OwnerUserId = "usr_own_dilini_03", AwardedContractorOrgId = "org_serendib_villas_02", Title = "Kandy Hillside Modern Villa", ProjectCode = "BZ-26-ACT02", ProjectType = "Eco Villas", Location = "105 Rajapihilla Mawatha, Kandy", District = "Kandy", StartDate = new DateOnly(2026, 6, 15), ExpectedCompletionDate = new DateOnly(2027, 3, 15), RequestedHandoverMonths = 9, CurrentPhase = "Finishing", BaselineBudgetMinorUnits = 3200000000L, ApprovedContractMinorUnits = 3250000000L, TotalPaidMinorUnits = 1950000000L, Status = "ACTIVE", DraftReadinessPct = 100, IsPrivateTender = true, CreatedAt = BaseSeedTime.AddDays(-150), UpdatedAt = BaseSeedTime.AddDays(24) },
            new Project { Id = "proj_active_galle_heritage", OwnerUserId = "usr_own_tharindu_04", AwardedContractorOrgId = "org_southern_heritage_03", Title = "Galle Fort Heritage Residence", ProjectCode = "BZ-26-ACT03", ProjectType = "Renovations", Location = "29 Lighthouse Street, Galle Fort", District = "Galle", StartDate = new DateOnly(2026, 5, 1), ExpectedCompletionDate = new DateOnly(2026, 12, 31), RequestedHandoverMonths = 8, CurrentPhase = "MEP & Finishes", BaselineBudgetMinorUnits = 1800000000L, ApprovedContractMinorUnits = 1820000000L, TotalPaidMinorUnits = 1456000000L, Status = "ACTIVE", DraftReadinessPct = 100, IsPrivateTender = true, CreatedAt = BaseSeedTime.AddDays(-175), UpdatedAt = BaseSeedTime.AddDays(25) },
            new Project { Id = "proj_active_negombo_lagoon", OwnerUserId = "usr_own_malini_05", AwardedContractorOrgId = "org_lanka_crest_01", Title = "Negombo Lagoon Residence", ProjectCode = "BZ-26-ACT04", ProjectType = "Residential", Location = "64 Porutota Road, Negombo", District = "Negombo", StartDate = new DateOnly(2026, 9, 10), ExpectedCompletionDate = new DateOnly(2027, 6, 10), RequestedHandoverMonths = 9, CurrentPhase = "Foundation", BaselineBudgetMinorUnits = 2400000000L, ApprovedContractMinorUnits = 2480000000L, TotalPaidMinorUnits = 620000000L, Status = "ACTIVE", DraftReadinessPct = 100, IsPrivateTender = true, CreatedAt = BaseSeedTime.AddDays(-80), UpdatedAt = BaseSeedTime.AddDays(24) },

            // Completed / Handover Project
            new Project { Id = "proj_completed_battaramulla", OwnerUserId = "usr_own_rohan_01", AwardedContractorOrgId = "org_lanka_crest_01", Title = "Battaramulla Modern Duplex", ProjectCode = "BZ-26-CMP01", ProjectType = "Residential", Location = "Pelawatta Junction, Battaramulla", District = "Colombo", StartDate = new DateOnly(2025, 11, 1), ExpectedCompletionDate = new DateOnly(2026, 9, 30), RequestedHandoverMonths = 11, CurrentPhase = "Handover", BaselineBudgetMinorUnits = 2900000000L, ApprovedContractMinorUnits = 2940000000L, TotalPaidMinorUnits = 2793000000L, Status = "COMPLETED", DraftReadinessPct = 100, IsPrivateTender = true, CreatedAt = BaseSeedTime.AddDays(-360), UpdatedAt = BaseSeedTime.AddDays(-10) }
        }
        .Where(p => !existingProjIds.Contains(p.Id) && !existingCodes.Contains(p.ProjectCode))
        .ToList();

        if (projects.Count > 0)
        {
            db.Projects.AddRange(projects);
            await db.SaveChangesAsync(ct);
        }

        var allProjIds = (await db.Projects.Select(p => p.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

        // Project Memberships
        var existingPmIds = (await db.Set<ProjectMembership>().Select(m => m.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var projectMemberships = new[]
        {
            ("pmem_ch_own", "proj_active_colombo_horizon", "usr_own_rohan_01", (string?)null, "Owner"),
            ("pmem_ch_pm", "proj_active_colombo_horizon", "usr_pm_crest_01", "org_lanka_crest_01", "ContractorPM"),
            ("pmem_ch_sup", "proj_active_colombo_horizon", "usr_sup_sunil_01", "org_lanka_crest_01", "SiteSupervisor"),
            ("pmem_ch_eng", "proj_active_colombo_horizon", "usr_sup_mahesh_02", "org_lanka_crest_01", "SiteEngineer"),
            ("pmem_kh_own", "proj_active_kandy_hillside", "usr_own_dilini_03", (string?)null, "Owner"),
            ("pmem_kh_pm", "proj_active_kandy_hillside", "usr_pm_serendib_02", "org_serendib_villas_02", "ContractorPM"),
            ("pmem_kh_sup", "proj_active_kandy_hillside", "usr_sup_kavinda_03", "org_serendib_villas_02", "SiteSupervisor"),
            ("pmem_gh_own", "proj_active_galle_heritage", "usr_own_tharindu_04", (string?)null, "Owner"),
            ("pmem_gh_pm", "proj_active_galle_heritage", "usr_pm_southern_03", "org_southern_heritage_03", "ContractorPM"),
            ("pmem_gh_sup", "proj_active_galle_heritage", "usr_sup_nimal_04", "org_southern_heritage_03", "SiteSupervisor"),
            ("pmem_nl_own", "proj_active_negombo_lagoon", "usr_own_malini_05", (string?)null, "Owner"),
            ("pmem_nl_pm", "proj_active_negombo_lagoon", "usr_pm_crest_01", "org_lanka_crest_01", "ContractorPM"),
            ("pmem_cmp_own", "proj_completed_battaramulla", "usr_own_rohan_01", (string?)null, "Owner"),
            ("pmem_cmp_pm", "proj_completed_battaramulla", "usr_pm_crest_01", "org_lanka_crest_01", "ContractorPM")
        }
        .Where(x => allProjIds.Contains(x.Item2) && userIds.Contains(x.Item3) && !existingPmIds.Contains(x.Item1))
        .Select(x => new ProjectMembership
        {
            Id = x.Item1, ProjectId = x.Item2, UserId = x.Item3, OrgId = x.Item4, Role = x.Item5,
            Status = "Active", StartsAt = BaseSeedTime.AddDays(-120), CreatedAt = BaseSeedTime.AddDays(-120)
        })
        .ToList();

        if (projectMemberships.Count > 0)
        {
            db.Set<ProjectMembership>().AddRange(projectMemberships);
            await db.SaveChangesAsync(ct);
        }

        // Tender Rounds, Invitations, Addenda, Quotations & Clarifications
        var existingRoundIds = (await db.Set<TenderRound>().Select(r => r.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var rounds = new[]
        {
            new TenderRound { Id = "tr_peradeniya_01", ProjectId = "proj_tender_peradeniya", OwnerUserId = "usr_own_rohan_01", Kind = "DirectRequest", Status = "Open", SubmissionDeadlineAt = BaseSeedTime.AddDays(38), TargetBudgetDisclosed = true, ScopeVersion = 1, CreatedAt = BaseSeedTime.AddDays(-10) },
            new TenderRound { Id = "tr_lakeside_02", ProjectId = "proj_tender_lakeside", OwnerUserId = "usr_own_charan_02", Kind = "PrivateTender", Status = "Evaluation", SubmissionDeadlineAt = BaseSeedTime.AddDays(34), TargetBudgetDisclosed = false, ScopeVersion = 2, CreatedAt = BaseSeedTime.AddDays(-16) },
            new TenderRound { Id = "tr_nugegoda_03", ProjectId = "proj_tender_nugegoda_plaza", OwnerUserId = "usr_own_kasun_06", Kind = "PrivateTender", Status = "Open", SubmissionDeadlineAt = BaseSeedTime.AddDays(45), TargetBudgetDisclosed = true, ScopeVersion = 1, CreatedAt = BaseSeedTime.AddDays(-8) },
            new TenderRound { Id = "tr_bentota_04", ProjectId = "proj_agree_bentota_villa", OwnerUserId = "usr_own_tharindu_04", Kind = "DirectRequest", Status = "Awarded", SubmissionDeadlineAt = BaseSeedTime.AddDays(-14), TargetBudgetDisclosed = false, ScopeVersion = 1, CreatedAt = BaseSeedTime.AddDays(-24) },
            new TenderRound { Id = "tr_colombo_horizon_05", ProjectId = "proj_active_colombo_horizon", OwnerUserId = "usr_own_rohan_01", Kind = "DirectRequest", Status = "Awarded", SubmissionDeadlineAt = BaseSeedTime.AddDays(-118), TargetBudgetDisclosed = false, ScopeVersion = 1, CreatedAt = BaseSeedTime.AddDays(-120) }
        }
        .Where(r => allProjIds.Contains(r.ProjectId) && userIds.Contains(r.OwnerUserId) && !existingRoundIds.Contains(r.Id))
        .ToList();

        if (rounds.Count > 0)
        {
            db.Set<TenderRound>().AddRange(rounds);
            await db.SaveChangesAsync(ct);
        }

        var allRoundIds = (await db.Set<TenderRound>().Select(r => r.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var existingInvIds = (await db.Set<TenderInvitation>().Select(i => i.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var invitations = new[]
        {
            new TenderInvitation { Id = "inv_crest_peradeniya", ProjectId = "proj_tender_peradeniya", OrgId = "org_lanka_crest_01", InvitedByUserId = "usr_own_rohan_01", TenderTitle = "Peradeniya Luxury Annex Direct Invitation", TenderRefNo = "TND-26-PERA-01", Status = "Invited", SubmissionDeadline = new DateOnly(2026, 12, 12), TenderRoundId = "tr_peradeniya_01", ResponseDueAt = BaseSeedTime.AddDays(34), CreatedAt = BaseSeedTime.AddDays(-10), UpdatedAt = BaseSeedTime.AddDays(-10) },
            new TenderInvitation { Id = "inv_crest_lakeside", ProjectId = "proj_tender_lakeside", OrgId = "org_lanka_crest_01", InvitedByUserId = "usr_own_charan_02", TenderTitle = "Lakeside Courtyard Villa Package", TenderRefNo = "TND-26-LAKE-01", Status = "Submitted", SubmissionDeadline = new DateOnly(2026, 12, 5), TenderRoundId = "tr_lakeside_02", AcceptedAt = BaseSeedTime.AddDays(-14), ResponseDueAt = BaseSeedTime.AddDays(30), CreatedAt = BaseSeedTime.AddDays(-16), UpdatedAt = BaseSeedTime.AddDays(-4) },
            new TenderInvitation { Id = "inv_serendib_lakeside", ProjectId = "proj_tender_lakeside", OrgId = "org_serendib_villas_02", InvitedByUserId = "usr_own_charan_02", TenderTitle = "Lakeside Courtyard Villa Package", TenderRefNo = "TND-26-LAKE-02", Status = "Submitted", SubmissionDeadline = new DateOnly(2026, 12, 5), TenderRoundId = "tr_lakeside_02", AcceptedAt = BaseSeedTime.AddDays(-13), ResponseDueAt = BaseSeedTime.AddDays(30), CreatedAt = BaseSeedTime.AddDays(-16), UpdatedAt = BaseSeedTime.AddDays(-3) },
            new TenderInvitation { Id = "inv_highland_lakeside", ProjectId = "proj_tender_lakeside", OrgId = "org_highland_structural_06", InvitedByUserId = "usr_own_charan_02", TenderTitle = "Lakeside Courtyard Villa Package", TenderRefNo = "TND-26-LAKE-03", Status = "Accepted", SubmissionDeadline = new DateOnly(2026, 12, 5), TenderRoundId = "tr_lakeside_02", AcceptedAt = BaseSeedTime.AddDays(-11), ResponseDueAt = BaseSeedTime.AddDays(30), CreatedAt = BaseSeedTime.AddDays(-16), UpdatedAt = BaseSeedTime.AddDays(-11) },
            new TenderInvitation { Id = "inv_crest_nugegoda", ProjectId = "proj_tender_nugegoda_plaza", OrgId = "org_lanka_crest_01", InvitedByUserId = "usr_own_kasun_06", TenderTitle = "Nugegoda Commercial Boutique Suites", TenderRefNo = "TND-26-NUG-01", Status = "Accepted", SubmissionDeadline = new DateOnly(2026, 12, 20), TenderRoundId = "tr_nugegoda_03", AcceptedAt = BaseSeedTime.AddDays(-6), ResponseDueAt = BaseSeedTime.AddDays(40), CreatedAt = BaseSeedTime.AddDays(-8), UpdatedAt = BaseSeedTime.AddDays(-6) },
            new TenderInvitation { Id = "inv_metro_nugegoda", ProjectId = "proj_tender_nugegoda_plaza", OrgId = "org_metro_steel_04", InvitedByUserId = "usr_own_kasun_06", TenderTitle = "Nugegoda Commercial Boutique Suites", TenderRefNo = "TND-26-NUG-02", Status = "Invited", SubmissionDeadline = new DateOnly(2026, 12, 20), TenderRoundId = "tr_nugegoda_03", ResponseDueAt = BaseSeedTime.AddDays(40), CreatedAt = BaseSeedTime.AddDays(-8), UpdatedAt = BaseSeedTime.AddDays(-8) },
            new TenderInvitation { Id = "inv_southern_bentota", ProjectId = "proj_agree_bentota_villa", OrgId = "org_southern_heritage_03", InvitedByUserId = "usr_own_tharindu_04", TenderTitle = "Bentota Riverfront Retreat", TenderRefNo = "TND-26-BENT-01", Status = "Submitted", SubmissionDeadline = new DateOnly(2026, 11, 15), TenderRoundId = "tr_bentota_04", AcceptedAt = BaseSeedTime.AddDays(-22), ResponseDueAt = BaseSeedTime.AddDays(-14), CreatedAt = BaseSeedTime.AddDays(-24), UpdatedAt = BaseSeedTime.AddDays(-15) },
            new TenderInvitation { Id = "inv_crest_colombo_horizon", ProjectId = "proj_active_colombo_horizon", OrgId = "org_lanka_crest_01", InvitedByUserId = "usr_own_rohan_01", TenderTitle = "Colombo Horizon Luxury Residence", TenderRefNo = "TND-26-CHZ-01", Status = "Submitted", SubmissionDeadline = new DateOnly(2026, 7, 25), TenderRoundId = "tr_colombo_horizon_05", AcceptedAt = BaseSeedTime.AddDays(-119), ResponseDueAt = BaseSeedTime.AddDays(-116), CreatedAt = BaseSeedTime.AddDays(-120), UpdatedAt = BaseSeedTime.AddDays(-118) }
        }
        .Where(i => allProjIds.Contains(i.ProjectId) && orgIds.Contains(i.OrgId) && allRoundIds.Contains(i.TenderRoundId) && !existingInvIds.Contains(i.Id))
        .ToList();

        if (invitations.Count > 0)
        {
            db.Set<TenderInvitation>().AddRange(invitations);
            await db.SaveChangesAsync(ct);
        }

        // Addendum note for Lakeside round
        var existingAddIds = (await db.Set<TenderAddendumNote>().Select(a => a.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        if (allRoundIds.Contains("tr_lakeside_02") && !existingAddIds.Contains("add_lakeside_v2"))
        {
            db.Set<TenderAddendumNote>().Add(new TenderAddendumNote
            {
                Id = "add_lakeside_v2",
                ProjectId = "proj_tender_lakeside",
                TenderRoundId = "tr_lakeside_02",
                AuthorUserId = "usr_own_charan_02",
                NoteText = "Addendum #1: Boundary retaining wall east elevation extended by 6 meters; waterproofing warranty extended to 10 years.",
                VersionNo = 2,
                CreatedAt = BaseSeedTime.AddDays(-7)
            });
            await db.SaveChangesAsync(ct);
        }

        // Quotations + Line Items + Clarifications + Pending Agreement
        var allInvIds = (await db.Set<TenderInvitation>().Select(i => i.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var existingQuoteIds = (await db.Set<Quotation>().Select(q => q.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var quotes = new[]
        {
            new Quotation
            {
                Id = "quote_crest_lakeside_v1", TenderInvitationId = "inv_crest_lakeside", ProjectId = "proj_tender_lakeside",
                OrgId = "org_lanka_crest_01", SubmittedByUserId = "usr_pm_crest_01", QuotationRefNo = "QTN-LC-26-101",
                TotalBidMinorUnits = 1825000000L, ProposedDurationMonths = 8,
                PaymentTermsText = "20% mobilization advance, 30% substructure, 30% superstructure, 15% finishes, 5% defect retention.",
                ValidityDays = 30, Status = "Submitted", VersionNo = 1,
                ProposedStartDate = new DateOnly(2026, 12, 15), EstimatedCompletionDate = new DateOnly(2027, 8, 15),
                CreatedAt = BaseSeedTime.AddDays(-6), UpdatedAt = BaseSeedTime.AddDays(-4), SubmittedAt = BaseSeedTime.AddDays(-4)
            },
            new Quotation
            {
                Id = "quote_serendib_lakeside_v1", TenderInvitationId = "inv_serendib_lakeside", ProjectId = "proj_tender_lakeside",
                OrgId = "org_serendib_villas_02", SubmittedByUserId = "usr_pm_serendib_02", QuotationRefNo = "QTN-SV-26-204",
                TotalBidMinorUnits = 1785000000L, ProposedDurationMonths = 8,
                PaymentTermsText = "15% advance against bank guarantee, staged milestone valuations monthly.",
                ValidityDays = 45, Status = "Submitted", VersionNo = 1,
                ProposedStartDate = new DateOnly(2026, 12, 20), EstimatedCompletionDate = new DateOnly(2027, 8, 20),
                CreatedAt = BaseSeedTime.AddDays(-5), UpdatedAt = BaseSeedTime.AddDays(-3), SubmittedAt = BaseSeedTime.AddDays(-3)
            },
            new Quotation
            {
                Id = "quote_crest_bentota_v1", TenderInvitationId = "inv_southern_bentota", ProjectId = "proj_agree_bentota_villa",
                OrgId = "org_southern_heritage_03", SubmittedByUserId = "usr_pm_southern_03", QuotationRefNo = "QTN-SH-26-088",
                TotalBidMinorUnits = 2580000000L, ProposedDurationMonths = 8,
                PaymentTermsText = "CIDA SBD/02 standard interim valuation certificates with 5% retention.",
                ValidityDays = 60, Status = "Submitted", VersionNo = 1,
                ProposedStartDate = new DateOnly(2026, 12, 15), EstimatedCompletionDate = new DateOnly(2027, 8, 15),
                CreatedAt = BaseSeedTime.AddDays(-19), UpdatedAt = BaseSeedTime.AddDays(-12), SubmittedAt = BaseSeedTime.AddDays(-15)
            },
            new Quotation
            {
                Id = "quote_crest_colombo_v1", TenderInvitationId = "inv_crest_colombo_horizon", ProjectId = "proj_active_colombo_horizon",
                OrgId = "org_lanka_crest_01", SubmittedByUserId = "usr_pm_crest_01", QuotationRefNo = "QTN-LC-26-042",
                TotalBidMinorUnits = 4500000000L, ProposedDurationMonths = 9,
                PaymentTermsText = "20% advance against bank guarantee; monthly CIDA interim valuations with 5% retention.",
                ValidityDays = 60, Status = "Submitted", VersionNo = 1,
                ProposedStartDate = new DateOnly(2026, 8, 1), EstimatedCompletionDate = new DateOnly(2027, 4, 30),
                CreatedAt = BaseSeedTime.AddDays(-119), UpdatedAt = BaseSeedTime.AddDays(-118), SubmittedAt = BaseSeedTime.AddDays(-118)
            }
        }
        .Where(q => allInvIds.Contains(q.TenderInvitationId) && allProjIds.Contains(q.ProjectId) && !existingQuoteIds.Contains(q.Id))
        .ToList();

        if (quotes.Count > 0)
        {
            db.Set<Quotation>().AddRange(quotes);
            await db.SaveChangesAsync(ct);

            // Back-link submitted quotations to invitations cleanly
            var crestInv = await db.Set<TenderInvitation>().FirstOrDefaultAsync(i => i.Id == "inv_crest_lakeside", ct);
            if (crestInv is not null && crestInv.SubmittedQuotationId is null) crestInv.SubmittedQuotationId = "quote_crest_lakeside_v1";
            var serInv = await db.Set<TenderInvitation>().FirstOrDefaultAsync(i => i.Id == "inv_serendib_lakeside", ct);
            if (serInv is not null && serInv.SubmittedQuotationId is null) serInv.SubmittedQuotationId = "quote_serendib_lakeside_v1";
            var bentotaInv = await db.Set<TenderInvitation>().FirstOrDefaultAsync(i => i.Id == "inv_southern_bentota", ct);
            if (bentotaInv is not null && bentotaInv.SubmittedQuotationId is null) bentotaInv.SubmittedQuotationId = "quote_crest_bentota_v1";
            var colomboInv = await db.Set<TenderInvitation>().FirstOrDefaultAsync(i => i.Id == "inv_crest_colombo_horizon", ct);
            if (colomboInv is not null && colomboInv.SubmittedQuotationId is null) colomboInv.SubmittedQuotationId = "quote_crest_colombo_v1";
            await db.SaveChangesAsync(ct);
        }

        var allQuoteIds = (await db.Set<Quotation>().Select(q => q.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var existingQliIds = (await db.Set<QuotationLineItem>().Select(l => l.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var qLines = new[]
        {
            new QuotationLineItem { Id = "qli_cl_01", QuotationId = "quote_crest_lakeside_v1", ItemCode = "BOQ-01", Description = "Substructure Excavation, Anti-Termite & Grade 25 Footings", Unit = "Item", Quantity = 1, RateMinorUnits = 420000000L, AmountMinorUnits = 420000000L, IsOptional = false, SortOrder = 1 },
            new QuotationLineItem { Id = "qli_cl_02", QuotationId = "quote_crest_lakeside_v1", ItemCode = "BOQ-02", Description = "RCC Superstructure Columns, Beams, Slab & Brick Masonry", Unit = "Item", Quantity = 1, RateMinorUnits = 785000000L, AmountMinorUnits = 785000000L, IsOptional = false, SortOrder = 2 },
            new QuotationLineItem { Id = "qli_cl_03", QuotationId = "quote_crest_lakeside_v1", ItemCode = "BOQ-03", Description = "Timber Roof Trusses, Insulated Cladding & Waterproofing", Unit = "Item", Quantity = 1, RateMinorUnits = 340000000L, AmountMinorUnits = 340000000L, IsOptional = false, SortOrder = 3 },
            new QuotationLineItem { Id = "qli_cl_04", QuotationId = "quote_crest_lakeside_v1", ItemCode = "BOQ-04", Description = "MEP First Fix, Electrical DB & Sanitary Rough-In", Unit = "Item", Quantity = 1, RateMinorUnits = 280000000L, AmountMinorUnits = 280000000L, IsOptional = false, SortOrder = 4 },
            new QuotationLineItem { Id = "qli_sv_01", QuotationId = "quote_serendib_lakeside_v1", ItemCode = "BOQ-01", Description = "Micro-Pile Foundation & Reinforced Tie Beams", Unit = "Item", Quantity = 1, RateMinorUnits = 445000000L, AmountMinorUnits = 445000000L, IsOptional = false, SortOrder = 1 },
            new QuotationLineItem { Id = "qli_sv_02", QuotationId = "quote_serendib_lakeside_v1", ItemCode = "BOQ-02", Description = "Superstructure Frame, Teak Joinery & Natural Lime Plasters", Unit = "Item", Quantity = 1, RateMinorUnits = 1340000000L, AmountMinorUnits = 1340000000L, IsOptional = false, SortOrder = 2 }
        }
        .Where(l => allQuoteIds.Contains(l.QuotationId) && !existingQliIds.Contains(l.Id))
        .ToList();

        if (qLines.Count > 0)
        {
            db.Set<QuotationLineItem>().AddRange(qLines);
            await db.SaveChangesAsync(ct);
        }

        // Seed Pending & Active Agreements
        var existingAgrIds = (await db.Set<Agreement>().Select(a => a.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var agreements = new[]
        {
            new Agreement
            {
                Id = "agr_bentota_pending_01", ProjectId = "proj_agree_bentota_villa", QuotationId = "quote_crest_bentota_v1",
                OrgId = "org_southern_heritage_03", OwnerUserId = "usr_own_tharindu_04", ContractRefNo = "AGR-2026-BENT-01",
                AgreedContractSumMinorUnits = 2580000000L, RetentionPct = 5.00m, DefectLiabilityMonths = 12,
                OwnerSigned = true, OwnerSignedAt = BaseSeedTime.AddDays(22), OwnerConfirmedByUserId = "usr_own_tharindu_04",
                ContractorSigned = false, ContractDocumentUrl = "/v1/files/agr_bentota_cida_sbd02.pdf",
                Status = "OwnerConfirmed", AgreementVersion = 1, QuotationVersion = 1,
                DocumentSha256 = Sha256Hex("agr_bentota_pending_01_v1"), AgreedStartDate = new DateOnly(2026, 12, 15),
                CreatedAt = BaseSeedTime.AddDays(20), UpdatedAt = BaseSeedTime.AddDays(22)
            },
            new Agreement
            {
                Id = "agr_colombo_horizon_01", ProjectId = "proj_active_colombo_horizon", QuotationId = "quote_crest_colombo_v1",
                OrgId = "org_lanka_crest_01", OwnerUserId = "usr_own_rohan_01", ContractRefNo = "AGR-2026-CMB-07",
                AgreedContractSumMinorUnits = 4500000000L, RetentionPct = 5.00m, DefectLiabilityMonths = 12,
                OwnerSigned = true, OwnerSignedAt = BaseSeedTime.AddDays(-115), OwnerConfirmedByUserId = "usr_own_rohan_01",
                ContractorSigned = true, ContractorSignedAt = BaseSeedTime.AddDays(-114), ContractorConfirmedByUserId = "usr_pm_crest_01",
                ContractDocumentUrl = "/v1/files/agr_colombo_horizon_signed.pdf",
                Status = "Activated", ActivatedAt = BaseSeedTime.AddDays(-114), AgreementVersion = 1, QuotationVersion = 1,
                DocumentSha256 = Sha256Hex("proj_active_colombo_horizon|quote_crest_colombo_v1|1|org_lanka_crest_01|4500000000"), AgreedStartDate = new DateOnly(2026, 8, 1),
                CreatedAt = BaseSeedTime.AddDays(-118), UpdatedAt = BaseSeedTime.AddDays(-114)
            }
        }
        .Where(a => allProjIds.Contains(a.ProjectId) && allQuoteIds.Contains(a.QuotationId) && !existingAgrIds.Contains(a.Id))
        .ToList();

        if (agreements.Count > 0)
        {
            db.Set<Agreement>().AddRange(agreements);
            await db.SaveChangesAsync(ct);
        }

        // Seed confirmation records & M3-08 consumed activation outbox event for Dev2 handoff
        var allAgrIds = (await db.Set<Agreement>().Select(a => a.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var existingSigIds = (await db.Set<AgreementSignature>().Select(s => s.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var signatures = new[]
        {
            new AgreementSignature
            {
                Id = "sig_bentota_own_01", AgreementId = "agr_bentota_pending_01", SignerUserId = "usr_own_tharindu_04",
                SignerRole = "Owner", Action = "platform-confirmation", AgreementVersion = 1,
                DocumentSha256 = Sha256Hex("agr_bentota_pending_01_v1"), SignedAt = BaseSeedTime.AddDays(22)
            },
            new AgreementSignature
            {
                Id = "sig_colombo_own_01", AgreementId = "agr_colombo_horizon_01", SignerUserId = "usr_own_rohan_01",
                SignerRole = "Owner", Action = "platform-confirmation", AgreementVersion = 1,
                DocumentSha256 = Sha256Hex("proj_active_colombo_horizon|quote_crest_colombo_v1|1|org_lanka_crest_01|4500000000"), SignedAt = BaseSeedTime.AddDays(-115)
            },
            new AgreementSignature
            {
                Id = "sig_colombo_pm_01", AgreementId = "agr_colombo_horizon_01", SignerUserId = "usr_pm_crest_01",
                SignerRole = "ContractorPm", Action = "platform-confirmation", AgreementVersion = 1,
                DocumentSha256 = Sha256Hex("proj_active_colombo_horizon|quote_crest_colombo_v1|1|org_lanka_crest_01|4500000000"), SignedAt = BaseSeedTime.AddDays(-114)
            }
        }
        .Where(s => allAgrIds.Contains(s.AgreementId) && userIds.Contains(s.SignerUserId) && !existingSigIds.Contains(s.Id))
        .ToList();

        if (signatures.Count > 0)
        {
            db.Set<AgreementSignature>().AddRange(signatures);
            await db.SaveChangesAsync(ct);
        }

        var existingOutboxIds = (await db.Set<ProjectActivationOutboxEvent>().Select(e => e.EventId).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        if (allProjIds.Contains("proj_active_colombo_horizon")
            && allAgrIds.Contains("agr_colombo_horizon_01")
            && allQuoteIds.Contains("quote_crest_colombo_v1")
            && !existingOutboxIds.Contains("act_proj_active_colombo_horizon_v1"))
        {
            var occurredAt = BaseSeedTime.AddDays(-114);
            var payloadJson = $$"""{"eventId":"act_proj_active_colombo_horizon_v1","schemaVersion":1,"projectId":"proj_active_colombo_horizon","agreementId":"agr_colombo_horizon_01","agreementVersion":1,"quotationId":"quote_crest_colombo_v1","quotationVersion":1,"occurredAt":"{{occurredAt:O}}"}""";
            db.Set<ProjectActivationOutboxEvent>().Add(new ProjectActivationOutboxEvent
            {
                Id = "out_colombo_horizon_01",
                EventId = "act_proj_active_colombo_horizon_v1",
                SchemaVersion = 1,
                ProjectId = "proj_active_colombo_horizon",
                AgreementId = "agr_colombo_horizon_01",
                AgreementVersion = 1,
                QuotationId = "quote_crest_colombo_v1",
                QuotationVersion = 1,
                PayloadJson = payloadJson,
                OccurredAt = occurredAt,
                PublishedAt = occurredAt,
                DeliveryAttempts = 1
            });
            await db.SaveChangesAsync(ct);
        }
    }

    private static async Task SeedActiveExecutionAndCommercialAsync(BuildZyncDbContext db, CancellationToken ct)
    {
        var projIds = (await db.Projects.Select(p => p.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var userIds = (await db.Users.Select(u => u.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        if (!projIds.Contains("proj_active_colombo_horizon")) return;

        var existingWpIds = (await db.Set<WorkPackage>().Select(w => w.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var workPackages = new[]
        {
            new WorkPackage { Id = "wp_ch_sub", ProjectId = "proj_active_colombo_horizon", Code = "WP-01", Title = "Substructure & Piling", Description = "Site clearing, soil excavation, Grade 25 foundation footings & plinth beams.", DisplayOrder = 1, CreatedAt = BaseSeedTime.AddDays(-110) },
            new WorkPackage { Id = "wp_ch_sup", ProjectId = "proj_active_colombo_horizon", Code = "WP-02", Title = "Superstructure Frame & Masonry", Description = "Ground/First floor RC frame, slab casting & 225mm clay brick walls.", DisplayOrder = 2, CreatedAt = BaseSeedTime.AddDays(-90) },
            new WorkPackage { Id = "wp_kh_fin", ProjectId = "proj_active_kandy_hillside", Code = "WP-03", Title = "Timber Roofing & Waterproofing", Description = "Burmese teak rafter framing & Torched membrane terrace.", DisplayOrder = 1, CreatedAt = BaseSeedTime.AddDays(-130) },
            new WorkPackage { Id = "wp_gh_res", ProjectId = "proj_active_galle_heritage", Code = "WP-01", Title = "Bastion Wall & Courtyard Finishes", Description = "Coral lime plastering, teak windows & bespoke terracotta tiling.", DisplayOrder = 1, CreatedAt = BaseSeedTime.AddDays(-160) },
            new WorkPackage { Id = "wp_cmp_fin", ProjectId = "proj_completed_battaramulla", Code = "WP-05", Title = "Practical Completion & Handover", Description = "Final snag rectification, statutory COC & key handover.", DisplayOrder = 1, CreatedAt = BaseSeedTime.AddDays(-45) }
        }
        .Where(w => projIds.Contains(w.ProjectId) && !existingWpIds.Contains(w.Id))
        .ToList();

        if (workPackages.Count > 0)
        {
            db.Set<WorkPackage>().AddRange(workPackages);
            await db.SaveChangesAsync(ct);
        }

        var existingMsIds = (await db.Set<Milestone>().Select(m => m.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var milestones = new[]
        {
            new Milestone { Id = "ms_ch_01_sub", ProjectId = "proj_active_colombo_horizon", WorkPackageId = "wp_ch_sub", Title = "Foundation Footings & Plinth Beam Cast", SequenceOrder = 1, WeightPercentage = 25.00m, TargetDate = new DateOnly(2026, 9, 30), Status = "Accepted", PlannedAmountMinorUnits = 1125000000L, TotalClaimableAmountMinorUnits = 1125000000L, IsLocked = true, ApprovedByOwnerAt = BaseSeedTime.AddDays(-45), CreatedAt = BaseSeedTime.AddDays(-110), BaselineLockedAt = BaseSeedTime.AddDays(-110) },
            new Milestone { Id = "ms_ch_02_sup", ProjectId = "proj_active_colombo_horizon", WorkPackageId = "wp_ch_sup", Title = "First Floor RC Slab & Column Casting", SequenceOrder = 2, WeightPercentage = 35.00m, TargetDate = new DateOnly(2026, 12, 20), Status = "InProgress", PlannedAmountMinorUnits = 1575000000L, TotalClaimableAmountMinorUnits = 1575000000L, IsLocked = true, CreatedAt = BaseSeedTime.AddDays(-90), BaselineLockedAt = BaseSeedTime.AddDays(-90) },
            new Milestone { Id = "ms_kh_01_fin", ProjectId = "proj_active_kandy_hillside", WorkPackageId = "wp_kh_fin", Title = "Exposed Teak Roof Framing & Waterproofing", SequenceOrder = 3, WeightPercentage = 30.00m, TargetDate = new DateOnly(2026, 12, 10), Status = "PublishedForOwner", PlannedAmountMinorUnits = 975000000L, TotalClaimableAmountMinorUnits = 975000000L, IsLocked = true, CreatedAt = BaseSeedTime.AddDays(-120), BaselineLockedAt = BaseSeedTime.AddDays(-120) },
            new Milestone { Id = "ms_gh_01_res", ProjectId = "proj_active_galle_heritage", WorkPackageId = "wp_gh_res", Title = "Heritage Timber Joinery & Lime Plaster", SequenceOrder = 4, WeightPercentage = 20.00m, TargetDate = new DateOnly(2026, 12, 15), Status = "InProgress", PlannedAmountMinorUnits = 364000000L, TotalClaimableAmountMinorUnits = 364000000L, IsLocked = true, CreatedAt = BaseSeedTime.AddDays(-150), BaselineLockedAt = BaseSeedTime.AddDays(-150) }
        }
        .Where(m => projIds.Contains(m.ProjectId) && !existingMsIds.Contains(m.Id))
        .ToList();

        if (milestones.Count > 0)
        {
            db.Set<Milestone>().AddRange(milestones);
            await db.SaveChangesAsync(ct);
        }

        var existingTaskIds = (await db.Set<ProjectTask>().Select(t => t.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var tasks = new[]
        {
            new ProjectTask { Id = "tsk_ch_01", ProjectId = "proj_active_colombo_horizon", MilestoneId = "ms_ch_01_sub", WorkPackageId = "wp_ch_sub", TaskCode = "T-101", Title = "Concrete Grade 25 Footing Pour & 28-Day Cube Test", Description = "18 pad footings cast with SLS Tokyo Super Cement and crushed aggregate.", AssignedToUserId = "usr_sup_sunil_01", Status = "Accepted", Priority = "High", PlannedStartDate = new DateOnly(2026, 8, 15), PlannedEndDate = new DateOnly(2026, 9, 10), ActualStartDate = new DateOnly(2026, 8, 15), ActualEndDate = new DateOnly(2026, 9, 8), CompletionPct = 100, SupervisorSignedOff = true, SupervisorSignedOffAt = BaseSeedTime.AddDays(-50), EvidencePhotos = """["/assets/images/Project 4tos/2058710d-574f-48eb-b61c-d06277e5a9fe.webp"]""", OwnerAccepted = true, OwnerAcceptedAt = BaseSeedTime.AddDays(-45), PublishedToOwner = true, PublishedByPmUserId = "usr_pm_crest_01", PublishedAt = BaseSeedTime.AddDays(-48), CreatedAt = BaseSeedTime.AddDays(-100), UpdatedAt = BaseSeedTime.AddDays(-45) },
            new ProjectTask { Id = "tsk_ch_02", ProjectId = "proj_active_colombo_horizon", MilestoneId = "ms_ch_02_sup", WorkPackageId = "wp_ch_sup", TaskCode = "T-201", Title = "First Floor Beam Rebar Tying (Y16/Y12 Lanwa Steel)", Description = "Structural reinforcement inspection prior to shuttering closure.", AssignedToUserId = "usr_sup_mahesh_02", Status = "PublishedToOwner", Priority = "High", PlannedStartDate = new DateOnly(2026, 11, 5), PlannedEndDate = new DateOnly(2026, 11, 28), ActualStartDate = new DateOnly(2026, 11, 6), CompletionPct = 90, SupervisorSignedOff = true, SupervisorSignedOffAt = BaseSeedTime.AddDays(22), EvidencePhotos = """["/assets/images/Project 4tos/524489aa-fd31-42cd-b7cf-21da04549d66.webp"]""", PublishedToOwner = true, PublishedByPmUserId = "usr_pm_crest_01", PublishedAt = BaseSeedTime.AddDays(23), CreatedAt = BaseSeedTime.AddDays(-30), UpdatedAt = BaseSeedTime.AddDays(23) },
            new ProjectTask { Id = "tsk_ch_03", ProjectId = "proj_active_colombo_horizon", MilestoneId = "ms_ch_02_sup", WorkPackageId = "wp_ch_sup", TaskCode = "T-202", Title = "Bathroom Terrace Waterproofing Flood Test (48 Hrs)", Description = "Master suite terrace elastomeric waterproofing membrane ponding test.", AssignedToUserId = "usr_sup_sunil_01", Status = "InProgress", Priority = "Medium", PlannedStartDate = new DateOnly(2026, 11, 20), PlannedEndDate = new DateOnly(2026, 12, 8), ActualStartDate = new DateOnly(2026, 11, 21), CompletionPct = 55, EvidencePhotos = "[]", CreatedAt = BaseSeedTime.AddDays(-15), UpdatedAt = BaseSeedTime.AddDays(24) }
        }
        .Where(t => projIds.Contains(t.ProjectId) && !existingTaskIds.Contains(t.Id))
        .ToList();

        if (tasks.Count > 0)
        {
            db.Set<ProjectTask>().AddRange(tasks);
            await db.SaveChangesAsync(ct);
        }

        // Claims, External Payments, Variations & Owner Decisions
        var existingClaimIds = (await db.Set<MilestoneClaim>().Select(c => c.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var claims = new[]
        {
            new MilestoneClaim { Id = "clm_ch_01", ProjectId = "proj_active_colombo_horizon", MilestoneId = "ms_ch_01_sub", ClaimNumber = "CLM-CH-001", ClaimType = "MilestoneProgress", BaseAmountMinorUnits = 1125000000L, VariationAmountMinorUnits = 0L, TotalClaimedMinorUnits = 1125000000L, Status = "Paid", SubmittedAt = BaseSeedTime.AddDays(-44), ApprovedAt = BaseSeedTime.AddDays(-42), ApprovedByOwnerUserId = "usr_own_rohan_01", CreatedAt = BaseSeedTime.AddDays(-44) },
            new MilestoneClaim { Id = "clm_ch_02", ProjectId = "proj_active_colombo_horizon", MilestoneId = "ms_ch_02_sup", ClaimNumber = "CLM-CH-002", ClaimType = "MilestoneProgress", BaseAmountMinorUnits = 450000000L, VariationAmountMinorUnits = 30000000L, TotalClaimedMinorUnits = 480000000L, Status = "Submitted", SubmittedAt = BaseSeedTime.AddDays(23), CreatedAt = BaseSeedTime.AddDays(23) }
        }
        .Where(c => projIds.Contains(c.ProjectId) && !existingClaimIds.Contains(c.Id))
        .ToList();

        if (claims.Count > 0)
        {
            db.Set<MilestoneClaim>().AddRange(claims);
            await db.SaveChangesAsync(ct);
        }

        var existingPayIds = (await db.Set<ExternalPaymentRecord>().Select(p => p.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        if (!existingPayIds.Contains("pay_ch_01"))
        {
            db.Set<ExternalPaymentRecord>().Add(new ExternalPaymentRecord
            {
                Id = "pay_ch_01", ClaimId = "clm_ch_01", ProjectId = "proj_active_colombo_horizon",
                PaymentRef = "CEFT-HNB-20260918-8821", PaymentMethod = "BankTransfer", BankName = "Hatton National Bank (Colombo 07)",
                AmountPaidMinorUnits = 1125000000L, ReceivedAmountMinorUnits = 1125000000L,
                PaymentDate = new DateOnly(2026, 9, 18), PmVerificationStatus = "Verified",
                VerifiedByPmUserId = "usr_pm_crest_01", VerifiedAt = BaseSeedTime.AddDays(-40),
                ReconciledAt = BaseSeedTime.AddDays(-40), Notes = "Cleared and reconciled against Interim Certificate #1.", CreatedAt = BaseSeedTime.AddDays(-41)
            });
            await db.SaveChangesAsync(ct);
        }

        var existingVarIds = (await db.Set<VariationRequest>().Select(v => v.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        if (!existingVarIds.Contains("var_ch_lighting_01"))
        {
            db.Set<VariationRequest>().Add(new VariationRequest
            {
                Id = "var_ch_lighting_01", ProjectId = "proj_active_colombo_horizon", RequestCode = "VAR-CH-001",
                Title = "Double-Height Atrium Architectural Lighting & Conduit Upgrade",
                Description = "Additional concealed LED cove channels and 3-phase dimming busbar in Colombo Horizon double-height living area.",
                CostImpactMinorUnits = 30000000L, TimeImpactDays = 4, InitiatorRole = "ContractorPM",
                InitiatorUserId = "usr_pm_crest_01", Status = "Approved", OwnerApprovalStatus = "Approved",
                ContractorApprovalStatus = "Approved", AppliedToContract = true, ApprovedAt = BaseSeedTime.AddDays(-12),
                CreatedAt = BaseSeedTime.AddDays(-18)
            });
            await db.SaveChangesAsync(ct);
        }

        // Chat thread + messages & Digital Handover
        var existingThreadIds = (await db.Set<ProjectChatThread>().Select(t => t.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        if (!existingThreadIds.Contains("thr_ch_general") && userIds.Contains("usr_own_rohan_01"))
        {
            db.Set<ProjectChatThread>().Add(new ProjectChatThread { Id = "thr_ch_general", ProjectId = "proj_active_colombo_horizon", ThreadKind = "ProjectGeneral", Visibility = "OwnerAndPm", CreatedByUserId = "usr_pm_crest_01", CreatedAt = BaseSeedTime.AddDays(-110) });
            await db.SaveChangesAsync(ct);

            db.Set<ProjectChatMessage>().AddRange(
                new ProjectChatMessage { Id = "msg_ch_01", ThreadId = "thr_ch_general", ProjectId = "proj_active_colombo_horizon", SenderUserId = "usr_pm_crest_01", BodyText = "Good morning Dr. Rohan, first-floor Y16 beam reinforcement inspection passed and photos are published for your review.", SourceLocale = "en", SentAt = BaseSeedTime.AddDays(23) },
                new ProjectChatMessage { Id = "msg_ch_02", ThreadId = "thr_ch_general", ProjectId = "proj_active_colombo_horizon", SenderUserId = "usr_own_rohan_01", BodyText = "Thanks Kamal — looks clean. Let's proceed with slab shuttering once waterproofing ponding test finishes.", SourceLocale = "en", SentAt = BaseSeedTime.AddDays(24) }
            );
            await db.SaveChangesAsync(ct);
        }

        var existingHandIds = (await db.Set<DigitalHandover>().Select(h => h.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        if (projIds.Contains("proj_completed_battaramulla") && !existingHandIds.Contains("hnd_cmp_01"))
        {
            db.Set<DigitalHandover>().Add(new DigitalHandover
            {
                Id = "hnd_cmp_01", ProjectId = "proj_completed_battaramulla", Status = "Accepted",
                CompletionCertificateUrl = "/v1/files/coc_battaramulla_signed.pdf", KeysHandedOverDate = new DateOnly(2026, 9, 28),
                WarrantyDocsPackUrl = "/v1/files/warranty_pack_battaramulla.zip", FinalPaymentCleared = true,
                HandedOverByPmUserId = "usr_pm_crest_01", AcknowledgedByOwnerUserId = "usr_own_rohan_01",
                SubmittedAt = BaseSeedTime.AddDays(-35), AcceptedByOwnerAt = BaseSeedTime.AddDays(-32), CreatedAt = BaseSeedTime.AddDays(-36)
            });
            await db.SaveChangesAsync(ct);
        }
    }

    private static async Task SeedFieldOpsAndProcurementAsync(BuildZyncDbContext db, CancellationToken ct)
    {
        var orgIds = (await db.Organisations.Select(o => o.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var projIds = (await db.Projects.Select(p => p.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        if (!orgIds.Contains("org_lanka_crest_01") || !projIds.Contains("proj_active_colombo_horizon")) return;

        var existingSaIds = (await db.Set<StaffAssignment>().Select(s => s.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var staffAssignments = new[]
        {
            new StaffAssignment { Id = "sa_sunil_ch", OrgId = "org_lanka_crest_01", UserId = "usr_sup_sunil_01", ProjectId = "proj_active_colombo_horizon", AssignedRole = "SiteSupervisor", AssignedByUserId = "usr_pm_crest_01", IsActive = true, AssignedAt = BaseSeedTime.AddDays(-110) },
            new StaffAssignment { Id = "sa_mahesh_ch", OrgId = "org_lanka_crest_01", UserId = "usr_sup_mahesh_02", ProjectId = "proj_active_colombo_horizon", AssignedRole = "SiteEngineer", AssignedByUserId = "usr_pm_crest_01", IsActive = true, AssignedAt = BaseSeedTime.AddDays(-100) },
            new StaffAssignment { Id = "sa_kavinda_kh", OrgId = "org_serendib_villas_02", UserId = "usr_sup_kavinda_03", ProjectId = "proj_active_kandy_hillside", AssignedRole = "SiteSupervisor", AssignedByUserId = "usr_pm_serendib_02", IsActive = true, AssignedAt = BaseSeedTime.AddDays(-130) },
            new StaffAssignment { Id = "sa_nimal_gh", OrgId = "org_southern_heritage_03", UserId = "usr_sup_nimal_04", ProjectId = "proj_active_galle_heritage", AssignedRole = "SiteSupervisor", AssignedByUserId = "usr_pm_southern_03", IsActive = true, AssignedAt = BaseSeedTime.AddDays(-150) }
        }
        .Where(s => !existingSaIds.Contains(s.Id))
        .ToList();

        if (staffAssignments.Count > 0)
        {
            db.Set<StaffAssignment>().AddRange(staffAssignments);
            await db.SaveChangesAsync(ct);
        }

        // Daily site reports + Workforce members + Vendors
        var existingDsrIds = (await db.Set<DailySiteReport>().Select(d => d.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        if (!existingDsrIds.Contains("dsr_ch_01"))
        {
            db.Set<DailySiteReport>().AddRange(
                new DailySiteReport { Id = "dsr_ch_01", ProjectId = "proj_active_colombo_horizon", ReportDate = new DateOnly(2026, 11, 25), WeatherCondition = "Partly Cloudy", TemperatureC = 30.5m, SiteSupervisorUserId = "usr_sup_sunil_01", SummaryOfWork = "Completed first floor slab perimeter edge beam shuttering & Y16 tie bar fixing.", LabourHeadcount = 14, MachineryOnSite = "Bar Bending Machine, Poker Vibrator", DeliveriesReceived = "80 Bags Tokyo Super Cement", Status = "Approved", PmApprovedAt = BaseSeedTime.AddDays(25), CreatedAt = BaseSeedTime.AddDays(24), VersionNo = 1, ReviewedByPmUserId = "usr_pm_crest_01", ReviewedAt = BaseSeedTime.AddDays(25), PublishedAt = BaseSeedTime.AddDays(25), PublishedByPmUserId = "usr_pm_crest_01" },
                new DailySiteReport { Id = "dsr_ch_02", ProjectId = "proj_active_colombo_horizon", ReportDate = new DateOnly(2026, 11, 26), WeatherCondition = "Clear", TemperatureC = 31.2m, SiteSupervisorUserId = "usr_sup_sunil_01", SummaryOfWork = "Electrical concealed conduits laid on slab deck; ponding test initiated at master bath.", LabourHeadcount = 16, MachineryOnSite = "2T Tower Hoist, Concrete Mixer", Status = "Submitted", CreatedAt = BaseSeedTime.AddDays(25), VersionNo = 1 }
            );
            await db.SaveChangesAsync(ct);
        }

        var existingWfIds = (await db.Set<WorkforceMember>().Select(w => w.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        if (!existingWfIds.Contains("wf_crest_01"))
        {
            db.Set<WorkforceMember>().AddRange(
                new WorkforceMember { Id = "wf_crest_01", OrgId = "org_lanka_crest_01", FullName = "Bandara Jayaweera", TradeType = "Mason", SkillLevel = "Master", DailyWageMinorUnits = 450000L, Phone = "+94 77 110 4421", Status = "Active", CreatedAt = BaseSeedTime.AddDays(-90) },
                new WorkforceMember { Id = "wf_crest_02", OrgId = "org_lanka_crest_01", FullName = "Saman Kumara", TradeType = "Bar Bender", SkillLevel = "Skilled", DailyWageMinorUnits = 420000L, Phone = "+94 71 224 9810", Status = "Active", CreatedAt = BaseSeedTime.AddDays(-90) },
                new WorkforceMember { Id = "wf_crest_03", OrgId = "org_lanka_crest_01", FullName = "Roshan Pradeep", TradeType = "Helper", SkillLevel = "General", DailyWageMinorUnits = 295000L, Phone = "+94 76 540 1129", Status = "Active", CreatedAt = BaseSeedTime.AddDays(-80) }
            );
            await db.SaveChangesAsync(ct);
        }

        var existingVendorIds = (await db.Set<ExternalVendor>().Select(v => v.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        if (!existingVendorIds.Contains("vnd_crest_lanwa"))
        {
            db.Set<ExternalVendor>().AddRange(
                new ExternalVendor { Id = "vnd_crest_lanwa", OrgId = "org_lanka_crest_01", VendorName = "Lanwa Sanstha Steel Distributors", ContactPerson = "K. Wijeratne", Phone = "+94 11 260 5500", Email = "sales@lanwadist.lk", Address = "Industrial Estate, Ekala, Ja-Ela", Category = "Structural Steel", Rating = 4.9m, IsActive = true, CreatedAt = BaseSeedTime.AddDays(-120) },
                new ExternalVendor { Id = "vnd_crest_lankatiles", OrgId = "org_lanka_crest_01", VendorName = "Lanka Walltiles Commercial Supply", ContactPerson = "M. Perera", Phone = "+94 11 259 1122", Email = "commercial@lankatiles.lk", Address = "Nawala Road, Rajagiriya", Category = "Finishes & Sanitary", Rating = 4.8m, IsActive = true, CreatedAt = BaseSeedTime.AddDays(-115) }
            );
            await db.SaveChangesAsync(ct);
        }
    }

    private static async Task SeedGovernanceAndNotificationsAsync(BuildZyncDbContext db, CancellationToken ct)
    {
        var userIds = (await db.Users.Select(u => u.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        if (!userIds.Contains("usr_adm_governance_01")) return;

        var existingAnnIds = (await db.Set<PlatformAnnouncement>().Select(a => a.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        if (!existingAnnIds.Contains("ann_cida_2026_renewal"))
        {
            db.Set<PlatformAnnouncement>().AddRange(
                new PlatformAnnouncement
                {
                    Id = "ann_cida_2026_renewal", Title = "CIDA 2026 Contractor Grade Verification Window",
                    Message = "Verified C1–C5 contractors whose CIDA registration expires before Q2 2027 can upload updated certificates via Company Profile -> Verification.",
                    TargetRoles = """["ContractorPm"]""", Priority = "High", BannerColor = "Orange", IsActive = true,
                    ValidFrom = BaseSeedTime.AddDays(-5), ValidUntil = BaseSeedTime.AddDays(60),
                    CreatedByAdminId = "usr_adm_governance_01", CreatedAt = BaseSeedTime.AddDays(-5)
                },
                new PlatformAnnouncement
                {
                    Id = "ann_boq_audit_standard", Title = "API v2.4 Blind Tender Privacy Enforcement Active",
                    Message = "Private tender budgets remain shielded until owner disclosure, ensuring equitable competitive BOQ submissions.",
                    TargetRoles = """["ProjectOwner","ContractorPm"]""", Priority = "Standard", BannerColor = "Blue", IsActive = true,
                    ValidFrom = BaseSeedTime.AddDays(-15), ValidUntil = BaseSeedTime.AddDays(90),
                    CreatedByAdminId = "usr_adm_governance_01", CreatedAt = BaseSeedTime.AddDays(-15)
                }
            );
            await db.SaveChangesAsync(ct);
        }

        var existingNotifIds = (await db.Set<Notification>().Select(n => n.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var notifs = new[]
        {
            new Notification { Id = "ntf_adm_01", RecipientUserId = "usr_adm_governance_01", Category = "Verification", Title = "New C3 Verification Queue Item", Body = "Jaffna Peninsula Civil Builders submitted CIDA C3 & BR documentation for audit.", DeepLinkRoute = "/verification", IsRead = false, CreatedAt = BaseSeedTime.AddDays(22), SourceEntityType = "VerificationRequest", SourceEntityId = "ver_req_jaffna_07" },
            new Notification { Id = "ntf_rohan_01", RecipientUserId = "usr_own_rohan_01", Category = "TaskPublished", Title = "Site Evidence Published — First Floor Rebar", Body = "Kamal Perera published inspection photos for T-201 on Colombo Horizon Luxury Residence.", DeepLinkRoute = "/workspace/proj_active_colombo_horizon", IsRead = false, ProjectId = "proj_active_colombo_horizon", CreatedAt = BaseSeedTime.AddDays(23), SourceEntityType = "ProjectTask", SourceEntityId = "tsk_ch_02" },
            new Notification { Id = "ntf_crest_01", RecipientUserId = "usr_pm_crest_01", Category = "TenderInvitation", Title = "Direct Tender Invitation Received", Body = "Dr. Rohan Wickramasinghe invited Lanka Crest Builders to quote for Peradeniya Luxury Annex.", DeepLinkRoute = "/tenders/inv_crest_peradeniya", IsRead = false, ProjectId = "proj_tender_peradeniya", CreatedAt = BaseSeedTime.AddDays(20), SourceEntityType = "TenderInvitation", SourceEntityId = "inv_crest_peradeniya" }
        }
        .Where(n => userIds.Contains(n.RecipientUserId) && !existingNotifIds.Contains(n.Id))
        .ToList();

        if (notifs.Count > 0)
        {
            db.Set<Notification>().AddRange(notifs);
            await db.SaveChangesAsync(ct);
        }

        var existingTplIds = (await db.Set<NotificationTemplate>().Select(t => t.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        if (!existingTplIds.Contains("tpl_tender_invite_en"))
        {
            db.Set<NotificationTemplate>().AddRange(
                new NotificationTemplate { Id = "tpl_tender_invite_en", TemplateKey = "TENDER_INVITE_RECEIVED", Channel = "Email", Locale = "en", VersionNo = 1, SubjectTemplate = "New Tender Invitation: {{ProjectTitle}}", BodyTemplate = "Hello {{ContractorName}}, you have been invited by {{OwnerName}} to review scope documents and submit a BOQ quotation before {{Deadline}}.", IsPublished = true, CreatedAt = BaseSeedTime.AddDays(-60) },
                new NotificationTemplate { Id = "tpl_claim_verified_en", TemplateKey = "PAYMENT_VERIFIED_RECEIPT", Channel = "Push", Locale = "en", VersionNo = 1, SubjectTemplate = "Payment Cleared — {{ProjectTitle}}", BodyTemplate = "Your external payment reference {{PaymentRef}} for LKR {{Amount}} has been reconciled by the Contractor PM.", IsPublished = true, CreatedAt = BaseSeedTime.AddDays(-45) }
            );
            await db.SaveChangesAsync(ct);
        }

        var existingAudIds = (await db.Set<AuditLogEvent>().Select(a => a.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        if (!existingAudIds.Contains("aud_seed_ver_01"))
        {
            db.Set<AuditLogEvent>().AddRange(
                new AuditLogEvent { Id = "aud_seed_ver_01", EntityType = "VerificationRequest", EntityId = "ver_req_crest_01", ActionType = "ApproveVerification", ActorUserId = "usr_adm_governance_01", ActorRole = "PlatformAdmin", ActorOrgId = "org_lanka_crest_01", Summary = "Approved CIDA C2 & Business Registration verification for Lanka Crest Builders (Pvt) Ltd.", OccurredAt = BaseSeedTime.AddDays(-150) },
                new AuditLogEvent { Id = "aud_seed_ver_02", EntityType = "VerificationRequest", EntityId = "ver_req_matara_08", ActionType = "RequestClarification", ActorUserId = "usr_adm_governance_01", ActorRole = "PlatformAdmin", ActorOrgId = "org_matara_coastal_08", Summary = "Requested clearer 2026 CIDA C4 renewal stamp from Matara Coastal Builders.", OccurredAt = BaseSeedTime.AddDays(-3) },
                new AuditLogEvent { Id = "aud_seed_agr_03", EntityType = "Agreement", EntityId = "agr_colombo_horizon_01", ActionType = "ActivateProjectAgreement", ActorUserId = "usr_pm_crest_01", ActorRole = "ContractorPm", ActorOrgId = "org_lanka_crest_01", ProjectId = "proj_active_colombo_horizon", Summary = "Dual-confirmed agreement AGR-2026-CMB-07 activated Colombo Horizon Luxury Residence.", OccurredAt = BaseSeedTime.AddDays(-114) }
            );
            await db.SaveChangesAsync(ct);
        }
    }

    private static string Sha256Hex(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
