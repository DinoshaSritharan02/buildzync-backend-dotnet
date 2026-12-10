using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BuildZync.Application.Features.CompanyVault;
using BuildZync.Application.Features.TenderApi;
using BuildZync.Application.Identity;
using BuildZync.Contracts;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Advisory;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Api.Endpoints.Tender;

public sealed record ContractorCompanyUpdateRequest(
    string? TradingName = null,
    string? LocationSummary = null,
    string? HeadOfficeAddress = null,
    string? Bio = null,
    IReadOnlyList<string>? ServiceCategories = null,
    IReadOnlyList<string>? ServiceDistricts = null,
    int? ExperienceYears = null,
    string? CoverImageUrl = null,
    string? FullName = null,
    string? NicNumber = null,
    string? Phone = null,
    string? LegalName = null,
    string? BusinessRegNo = null,
    string? CidaRegNo = null,
    string? CidaGrade = null,
    string? CidaSpecialty = null,
    string? CidaExpiresAt = null);

public sealed record ContractorPortfolioCreateRequest(
    string Title,
    string Category,
    string? Year = null,
    string? CompletionYear = null,
    string? Size = null,
    string? SizeDescription = null,
    string? ImageUrl = null,
    string? Description = null);

public sealed record VerificationEvidenceFileInput(
    string? FileId = null,
    string? DocType = null,
    string? FileName = null,
    string? SizeLabel = null,
    string? FileUrl = null,
    string? FileAssetId = null);

public sealed record ContractorVerificationSubmitRequest(
    IReadOnlyList<VerificationEvidenceFileInput>? Files = null,
    IReadOnlyList<string>? DocumentFileAssetIds = null,
    string? CidaDocUrl = null,
    string? BrnDocUrl = null,
    string? TaxClearanceUrl = null,
    string? AppealStatement = null,
    string? Notes = null,
    string? RequestedTier = null,
    string? FullName = null,
    string? NicNumber = null,
    string? RegisteredBusinessName = null,
    string? BusinessRegNo = null,
    string? CidaRegNo = null,
    string? CidaGrade = null,
    string? CidaSpecialty = null,
    string? CidaExpiresAt = null);

public sealed record CompanyAiVaultConfigRequest(
    string? PricingStyle = null,
    int? BaseRatePerSqFtLkr = null,
    int? TargetProfitMarginPct = null,
    int? OverheadPct = null,
    int? MasonDailyRateLkr = null,
    int? HelperDailyRateLkr = null,
    string? PreferredFinishBrands = null,
    int? WarrantyMonths = null,
    IReadOnlyList<string>? StandardInclusions = null,
    IReadOnlyList<string>? StandardExclusions = null,
    string? CostNotes = null);

public sealed record CompanyAiVaultDocCreateRequest(
    string? Title = null,
    string? DocumentTitle = null,
    string? DocType = null,
    string? FileName = null,
    string? FileUrl = null,
    string? SizeLabel = null,
    long? FileSizeBytes = null,
    string? MimeType = null,
    string? FileAssetId = null,
    string? CustomNotes = null);

/// <summary>
/// M2-09 & M2-12 Contractor Company Profile, Portfolio, Verification Submissions, and Company AI Vault APIs.
/// </summary>
public static class ContractorCompanyEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapContractorCompanyEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var company = endpoints.MapGroup("/v1/contractor/company")
            .WithTags("Contractor - Company & Vault")
            .RequireAuthorization()
            .RequireCors("BuildZyncSessionBrowser");
        company.MapGet("", GetCompanyProfile);
        company.MapPatch("", UpdateCompanyProfile);
        company.MapGet("/service-categories", GetServiceCategories);
        company.MapPost("/portfolio", AddPortfolioItem);
        company.MapDelete("/portfolio/{portfolioId}", DeletePortfolioItem);

        company.MapGet("/verification", GetLatestVerification);
        company.MapPost("/verification", SubmitVerification);
        company.MapGet("/verification-submissions", ListVerificationSubmissions);
        company.MapPost("/verification-submissions", SubmitVerification);
        company.MapPost("/verification-submissions/{submissionId}/corrections", ResubmitVerificationCorrections);

        company.MapGet("/ai-vault", GetCompanyAiVault);
        company.MapPut("/ai-vault", SaveCompanyAiVaultConfig);
        company.MapPost("/ai-vault", SaveCompanyAiVaultConfig);
        company.MapGet("/ai-vault/documents", ListCompanyAiVaultDocs);
        company.MapPost("/ai-vault/documents", UploadCompanyAiVaultDoc);
        company.MapDelete("/ai-vault/documents/{documentId}", DeleteCompanyAiVaultDoc);
        company.MapPost("/ai-vault/query", QueryCompanyAiVault);

        return endpoints;
    }

    private static async Task<IResult> GetCompanyProfile(
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var (actor, org, user, error) = await ResolveContractorOrganisationAsync(http, db, cancellationToken);
        if (error is not null || org is null) return error!;

        var portfolio = await db.Set<OrganisationPortfolioItem>()
            .AsNoTracking()
            .Where(p => p.OrgId == org.Id)
            .OrderByDescending(p => p.CompletionYear)
            .ThenBy(p => p.Id)
            .Select(p => MapPortfolio(p))
            .ToArrayAsync(cancellationToken);

        var reviews = await LoadVerifiedReviewsAsync(db, org.Id, cancellationToken);
        return Results.Ok(MapOrganisationDto(org, portfolio, reviews, user));
    }

    private static async Task<IResult> GetServiceCategories(
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var (_, _, _, error) = await ResolveContractorOrganisationAsync(http, db, cancellationToken);
        if (error is not null) return error!;

        var rows = await db.Set<BuildZync.Domain.Modules.ReferenceData.ServiceCategory>()
            .AsNoTracking()
            .OrderBy(c => c.DisplayOrder)
            .ThenBy(c => c.NameEn)
            .ToArrayAsync(cancellationToken);

        if (rows.Length > 0)
        {
            return Results.Ok(new
            {
                items = rows.Select(c => new
                {
                    id = c.Id,
                    code = c.Code,
                    name = c.NameEn,
                    nameEn = c.NameEn,
                    nameTa = c.NameTa,
                    nameSi = c.NameSi,
                    iconName = c.IconName,
                    status = c.IsActive ? "Active" : "Inactive"
                }).ToArray()
            });
        }

        return Results.Ok(new
        {
            items = new[]
            {
                new { id = "cat-res", code = "RESIDENTIAL", name = "Residential", nameEn = "Residential", nameTa = "வீட்டுக் கட்டுமானம்", nameSi = "නේවාසික", iconName = "home", status = "Active" },
                new { id = "cat-eco", code = "ECO_VILLA", name = "Eco Villas", nameEn = "Eco Villas", nameTa = "சுற்றுச்சூழல் வில்லா", nameSi = "පරිසර හිතකාමී විලා", iconName = "leaf", status = "Active" },
                new { id = "cat-ren", code = "RENOVATION", name = "Renovations", nameEn = "Renovations", nameTa = "புதுப்பித்தல்", nameSi = "අලුත්වැඩියා", iconName = "wrench", status = "Active" },
                new { id = "cat-com", code = "COMMERCIAL", name = "Commercial", nameEn = "Commercial", nameTa = "வணிகக் கட்டிடம்", nameSi = "වාණිජ", iconName = "building", status = "Active" }
            }
        });
    }

    private static async Task<IResult> UpdateCompanyProfile(
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var (actor, org, user, error) = await ResolveContractorOrganisationAsync(http, db, cancellationToken, asTracking: true);
        if (error is not null || actor is null || org is null) return error!;

        var (ok, req) = await ReadJsonAsync<ContractorCompanyUpdateRequest>(http.Request, cancellationToken);
        if (!ok || req is null)
        {
            return ProblemResult("invalid-metadata", http.TraceIdentifier, "Invalid company profile update payload.");
        }

        if (!string.IsNullOrWhiteSpace(req.TradingName)) org.TradingName = req.TradingName.Trim();
        if (!string.IsNullOrWhiteSpace(req.LegalName)) org.LegalName = req.LegalName.Trim();
        if (!string.IsNullOrWhiteSpace(req.BusinessRegNo)) org.BusinessRegNo = req.BusinessRegNo.Trim();
        if (req.CidaRegNo is not null) org.CidaRegNo = string.IsNullOrWhiteSpace(req.CidaRegNo) ? null : req.CidaRegNo.Trim();
        if (!string.IsNullOrWhiteSpace(req.CidaGrade)) org.CidaGrade = req.CidaGrade.Trim();
        if (req.CidaSpecialty is not null) org.CidaSpecialty = string.IsNullOrWhiteSpace(req.CidaSpecialty) ? null : req.CidaSpecialty.Trim();
        if (!string.IsNullOrWhiteSpace(req.CidaExpiresAt) && DateOnly.TryParse(req.CidaExpiresAt.Trim(), out var parsedCidaExp))
        {
            org.CidaExpiresAt = parsedCidaExp;
        }
        if (!string.IsNullOrWhiteSpace(req.LocationSummary)) org.LocationSummary = req.LocationSummary.Trim();
        if (req.HeadOfficeAddress is not null) org.HeadOfficeAddress = req.HeadOfficeAddress.Trim();
        if (req.Bio is not null) org.Bio = req.Bio.Trim();
        if (req.ServiceCategories is not null)
        {
            org.ServiceCategories = req.ServiceCategories
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Select(c => c.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        if (req.ServiceDistricts is not null)
        {
            org.ServiceDistricts = req.ServiceDistricts
                .Where(d => !string.IsNullOrWhiteSpace(d))
                .Select(d => d.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        if (req.ExperienceYears is >= 0) org.ExperienceYears = req.ExperienceYears.Value;
        if (req.CoverImageUrl is not null) org.CoverImageUrl = req.CoverImageUrl.Trim();

        User? trackedUser = user;
        if (user is not null && (!string.IsNullOrWhiteSpace(req.FullName) || req.NicNumber is not null || !string.IsNullOrWhiteSpace(req.Phone)))
        {
            trackedUser = await db.Users.SingleOrDefaultAsync(u => u.Id == user.Id, cancellationToken);
            if (trackedUser is not null)
            {
                if (!string.IsNullOrWhiteSpace(req.FullName)) trackedUser.FullName = req.FullName.Trim();
                if (req.NicNumber is not null) trackedUser.NicNumber = string.IsNullOrWhiteSpace(req.NicNumber) ? null : req.NicNumber.Trim();
                if (!string.IsNullOrWhiteSpace(req.Phone)) trackedUser.Phone = req.Phone.Trim();
            }
        }

        db.Set<AuditLogEvent>().Add(new AuditLogEvent
        {
            Id = "aud_" + Guid.NewGuid().ToString("N"),
            EntityType = "Organisation",
            EntityId = org.Id,
            ActionType = "ContractorProfileUpdated",
            ActorUserId = actor.UserId,
            ActorRole = actor.Role.ToString(),
            ActorOrgId = org.Id,
            Summary = $"Updated contractor company profile for '{org.TradingName}'.",
            OccurredAt = DateTimeOffset.UtcNow,
            RequestId = http.TraceIdentifier
        });

        await db.SaveChangesAsync(cancellationToken);

        var portfolio = await db.Set<OrganisationPortfolioItem>()
            .AsNoTracking()
            .Where(p => p.OrgId == org.Id)
            .OrderByDescending(p => p.CompletionYear)
            .Select(p => MapPortfolio(p))
            .ToArrayAsync(cancellationToken);

        var reviews = await LoadVerifiedReviewsAsync(db, org.Id, cancellationToken);
        return Results.Ok(MapOrganisationDto(org, portfolio, reviews, trackedUser));
    }

    private static async Task<IResult> AddPortfolioItem(
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var (actor, org, _, error) = await ResolveContractorOrganisationAsync(http, db, cancellationToken);
        if (error is not null || actor is null || org is null) return error!;

        var (ok, req) = await ReadJsonAsync<ContractorPortfolioCreateRequest>(http.Request, cancellationToken);
        if (!ok || req is null || string.IsNullOrWhiteSpace(req.Title) || string.IsNullOrWhiteSpace(req.Category))
        {
            return ProblemResult("invalid-metadata", http.TraceIdentifier, "Portfolio title and category are required.");
        }

        var year = (!string.IsNullOrWhiteSpace(req.CompletionYear) ? req.CompletionYear : req.Year)?.Trim();
        var size = (!string.IsNullOrWhiteSpace(req.SizeDescription) ? req.SizeDescription : req.Size)?.Trim();

        var item = new OrganisationPortfolioItem
        {
            Id = "pf_" + Guid.NewGuid().ToString("N")[..16],
            OrgId = org.Id,
            Title = req.Title.Trim(),
            Category = req.Category.Trim(),
            CompletionYear = string.IsNullOrWhiteSpace(year) ? DateTimeOffset.UtcNow.Year.ToString() : year,
            SizeDescription = string.IsNullOrWhiteSpace(size) ? "N/A" : size,
            ImageUrl = string.IsNullOrWhiteSpace(req.ImageUrl) ? "/assets/images/phase1/portfolio_1.png" : req.ImageUrl.Trim(),
            Description = req.Description?.Trim()
        };

        db.Set<OrganisationPortfolioItem>().Add(item);
        await db.SaveChangesAsync(cancellationToken);
        return Results.Created($"/v1/contractor/company/portfolio/{item.Id}", MapPortfolio(item));
    }

    private static async Task<IResult> DeletePortfolioItem(
        string portfolioId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var (_, org, _, error) = await ResolveContractorOrganisationAsync(http, db, cancellationToken);
        if (error is not null || org is null) return error!;

        var deleted = await db.Set<OrganisationPortfolioItem>()
            .Where(p => p.Id == portfolioId && p.OrgId == org.Id)
            .ExecuteDeleteAsync(cancellationToken);

        return deleted == 0
            ? ProblemResult("not-found", http.TraceIdentifier)
            : Results.NoContent();
    }

    private static async Task<IResult> GetLatestVerification(
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var (_, org, user, error) = await ResolveContractorOrganisationAsync(http, db, cancellationToken);
        if (error is not null || org is null || user is null) return error!;

        var latest = await db.Set<VerificationRequest>()
            .AsNoTracking()
            .Where(v => v.OrgId == org.Id)
            .OrderByDescending(v => v.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (latest is null)
        {
            return Results.Ok(new
            {
                id = $"ver_{org.Id}",
                orgId = org.Id,
                companyName = org.LegalName,
                applicantName = user.FullName,
                applicantEmail = user.Email,
                businessRegNo = org.BusinessRegNo,
                cidaGrade = org.CidaGrade,
                accountStateSnapshot = user.AccountState,
                verificationState = FormatDisplayVerificationState(org.VerificationState),
                currentEvidenceVersion = 0,
                evidenceHistory = Array.Empty<object>(),
                checklist = Array.Empty<object>(),
                decisionHistory = Array.Empty<object>(),
                submittedAt = org.CreatedAt
            });
        }

        var decisions = await db.Set<VerificationDecisionHistory>()
            .AsNoTracking()
            .Where(d => d.VerificationRequestId == latest.Id)
            .OrderByDescending(d => d.DecidedAt)
            .ToArrayAsync(cancellationToken);

        var count = await db.Set<VerificationRequest>()
            .AsNoTracking()
            .CountAsync(v => v.OrgId == org.Id, cancellationToken);

        return Results.Ok(MapContractorVerificationResponse(latest, org, user, count, decisions));
    }

    private static async Task<IResult> ListVerificationSubmissions(
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var (_, org, user, error) = await ResolveContractorOrganisationAsync(http, db, cancellationToken);
        if (error is not null || org is null || user is null) return error!;

        var rows = await db.Set<VerificationRequest>()
            .AsNoTracking()
            .Where(v => v.OrgId == org.Id)
            .OrderByDescending(v => v.CreatedAt)
            .ToListAsync(cancellationToken);

        var decisionRows = await db.Set<VerificationDecisionHistory>()
            .AsNoTracking()
            .Where(d => d.OrgId == org.Id)
            .OrderByDescending(d => d.DecidedAt)
            .ToListAsync(cancellationToken);

        var items = rows
            .Select((row, index) => MapContractorVerificationResponse(
                row,
                org,
                user,
                rows.Count - index,
                decisionRows.Where(d => d.VerificationRequestId == row.Id).ToArray()))
            .ToArray();

        return Results.Ok(new { items });
    }

    private static async Task<IResult> SubmitVerification(
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var (actor, org, user, error) = await ResolveContractorOrganisationAsync(http, db, cancellationToken, asTracking: true);
        if (error is not null || actor is null || org is null || user is null) return error!;

        var (ok, req) = await ReadJsonAsync<ContractorVerificationSubmitRequest>(http.Request, cancellationToken);
        if (!ok || req is null)
        {
            return ProblemResult("invalid-metadata", http.TraceIdentifier, "Valid verification submission payload is required.");
        }

        var explicitTier = ContractorVerificationTiers.Normalize(req.RequestedTier);
        var hasCidaFile = !string.IsNullOrWhiteSpace(req.CidaDocUrl)
            || (req.Files ?? []).Any(f => (f.DocType ?? string.Empty).Contains("CIDA", StringComparison.OrdinalIgnoreCase));
        var hasBrnFile = !string.IsNullOrWhiteSpace(req.BrnDocUrl)
            || (req.Files ?? []).Any(f => (f.DocType ?? string.Empty).Contains("BR", StringComparison.OrdinalIgnoreCase)
                || (f.DocType ?? string.Empty).Contains("Business", StringComparison.OrdinalIgnoreCase));

        var requestedTier = explicitTier != ContractorVerificationTiers.None
            ? explicitTier
            : hasCidaFile
                ? ContractorVerificationTiers.CidaVerified
                : hasBrnFile
                    ? ContractorVerificationTiers.BusinessVerified
                    : ContractorVerificationTiers.IdentityVerified;

        var cidaDoc = req.CidaDocUrl?.Trim()
            ?? req.Files?.FirstOrDefault(f => (f.DocType ?? string.Empty).Contains("CIDA", StringComparison.OrdinalIgnoreCase))?.FileUrl
            ?? req.Files?.FirstOrDefault(f => (f.DocType ?? string.Empty).Contains("CIDA", StringComparison.OrdinalIgnoreCase))?.FileName
            ?? string.Empty;

        var brnDoc = req.BrnDocUrl?.Trim()
            ?? req.Files?.FirstOrDefault(f => (f.DocType ?? string.Empty).Contains("BR", StringComparison.OrdinalIgnoreCase)
                || (f.DocType ?? string.Empty).Contains("Business", StringComparison.OrdinalIgnoreCase))?.FileUrl
            ?? req.Files?.FirstOrDefault(f => (f.DocType ?? string.Empty).Contains("BR", StringComparison.OrdinalIgnoreCase)
                || (f.DocType ?? string.Empty).Contains("Business", StringComparison.OrdinalIgnoreCase))?.FileName
            ?? string.Empty;

        var hasAnyEvidence = (req.Files is { Count: > 0 })
            || (req.DocumentFileAssetIds is { Count: > 0 })
            || !string.IsNullOrWhiteSpace(cidaDoc)
            || !string.IsNullOrWhiteSpace(brnDoc);

        if (!hasAnyEvidence)
        {
            return ProblemResult("invalid-metadata", http.TraceIdentifier, "At least one verification document is required.");
        }

        var trackedUser = await db.Users.SingleOrDefaultAsync(u => u.Id == user.Id, cancellationToken);
        if (trackedUser is not null)
        {
            if (!string.IsNullOrWhiteSpace(req.FullName)) trackedUser.FullName = req.FullName.Trim();
            if (!string.IsNullOrWhiteSpace(req.NicNumber)) trackedUser.NicNumber = req.NicNumber.Trim();
        }
        if (!string.IsNullOrWhiteSpace(req.RegisteredBusinessName)) org.LegalName = req.RegisteredBusinessName.Trim();
        if (!string.IsNullOrWhiteSpace(req.BusinessRegNo)) org.BusinessRegNo = req.BusinessRegNo.Trim();
        if (!string.IsNullOrWhiteSpace(req.CidaRegNo)) org.CidaRegNo = req.CidaRegNo.Trim();
        if (!string.IsNullOrWhiteSpace(req.CidaGrade)) org.CidaGrade = req.CidaGrade.Trim();
        if (!string.IsNullOrWhiteSpace(req.CidaSpecialty)) org.CidaSpecialty = req.CidaSpecialty.Trim();
        if (!string.IsNullOrWhiteSpace(req.CidaExpiresAt) && DateOnly.TryParse(req.CidaExpiresAt.Trim(), out var parsedSubmitCidaExp))
        {
            org.CidaExpiresAt = parsedSubmitCidaExp;
        }

        var taxDoc = req.TaxClearanceUrl?.Trim();

        var submittedAssetIds = (req.DocumentFileAssetIds ?? [])
            .Concat((req.Files ?? []).Select(f => f.FileAssetId))
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (submittedAssetIds.Length > 0)
        {
            var ownedAssets = await db.Set<FileAsset>()
                .Where(a => submittedAssetIds.Contains(a.Id)
                    && (a.UploadedByUserId == user.Id || a.OrgId == org.Id)
                    && (a.StorageState == "Active" || a.StorageState == "Stored"))
                .ToListAsync(cancellationToken);

            foreach (var owned in ownedAssets)
            {
                owned.OrgId ??= org.Id;
                owned.AccessClass = "VerificationEvidence";
            }
        }

        var initialPlaceholder = await db.Set<VerificationRequest>()
            .Where(v => v.OrgId == org.Id && v.Status == "PendingReview" && v.CidaCertificateFileUrl == "pending_upload")
            .OrderByDescending(v => v.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        var existingCount = await db.Set<VerificationRequest>()
            .AsNoTracking()
            .CountAsync(v => v.OrgId == org.Id && v.CidaCertificateFileUrl != "pending_upload", cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var metadata = JsonSerializer.Serialize(new
        {
            rowVersion = 1,
            evidenceVersion = existingCount + 1,
            requestedTier,
            submittedMetadata = new
            {
                fullName = trackedUser?.FullName ?? user.FullName,
                nicNumber = trackedUser?.NicNumber ?? user.NicNumber,
                registeredBusinessName = org.LegalName,
                businessRegNo = org.BusinessRegNo,
                cidaRegNo = org.CidaRegNo,
                cidaGrade = org.CidaGrade,
                cidaSpecialty = org.CidaSpecialty,
                cidaExpiresAt = org.CidaExpiresAt?.ToString("yyyy-MM-dd")
            },
            appealStatement = (req.AppealStatement ?? req.Notes)?.Trim(),
            files = (req.Files ?? []).Select((f, idx) =>
            {
                var linkedAssetId = !string.IsNullOrWhiteSpace(f.FileAssetId)
                    ? f.FileAssetId.Trim()
                    : (idx < submittedAssetIds.Length ? submittedAssetIds[idx] : null);
                return new
                {
                    fileId = string.IsNullOrWhiteSpace(f.FileId) ? $"verf_{idx + 1}_{Guid.NewGuid().ToString("N")[..8]}" : f.FileId.Trim(),
                    fileAssetId = linkedAssetId,
                    docType = string.IsNullOrWhiteSpace(f.DocType) ? "Supporting Document" : f.DocType.Trim(),
                    fileName = string.IsNullOrWhiteSpace(f.FileName) ? "evidence.pdf" : f.FileName.Trim(),
                    sizeLabel = string.IsNullOrWhiteSpace(f.SizeLabel) ? "1.0 MB" : f.SizeLabel.Trim(),
                    fileUrl = !string.IsNullOrWhiteSpace(f.FileUrl)
                        ? f.FileUrl
                        : (!string.IsNullOrWhiteSpace(linkedAssetId) ? $"/v1/files/{linkedAssetId}/download-url" : null)
                };
            }).ToArray(),
            checklist = DefaultChecklist()
        }, Json);

        VerificationRequest entity;
        if (initialPlaceholder is not null)
        {
            initialPlaceholder.SubmittedByUserId = user.Id;
            initialPlaceholder.CidaCertificateFileUrl = cidaDoc;
            initialPlaceholder.BrnDocumentUrl = brnDoc;
            initialPlaceholder.TaxClearanceUrl = taxDoc;
            initialPlaceholder.Status = "PendingReview";
            initialPlaceholder.ChecklistState = metadata;
            initialPlaceholder.CreatedAt = now;
            entity = initialPlaceholder;
        }
        else
        {
            entity = new VerificationRequest
            {
                Id = "ver_" + Guid.NewGuid().ToString("N")[..16],
                OrgId = org.Id,
                SubmittedByUserId = user.Id,
                CidaCertificateFileUrl = cidaDoc,
                BrnDocumentUrl = brnDoc,
                TaxClearanceUrl = taxDoc,
                Status = "PendingReview",
                ChecklistState = metadata,
                CreatedAt = now
            };
            db.Set<VerificationRequest>().Add(entity);
        }

        if (!string.Equals(org.VerificationState, "Verified", StringComparison.Ordinal))
        {
            org.VerificationState = "PendingReview";
        }

        db.Set<AuditLogEvent>().Add(new AuditLogEvent
        {
            Id = "aud_" + Guid.NewGuid().ToString("N"),
            EntityType = "VerificationRequest",
            EntityId = entity.Id,
            ActionType = "VerificationEvidenceSubmitted",
            ActorUserId = user.Id,
            ActorRole = actor.Role.ToString(),
            ActorOrgId = org.Id,
            Summary = $"Contractor '{org.LegalName}' submitted verification evidence v{existingCount + 1}.",
            OccurredAt = now,
            RequestId = http.TraceIdentifier
        });

        var adminIds = await db.Users.AsNoTracking()
            .Where(u => u.AccountCategory == AccountCategories.PlatformAdmin && u.AccountState == AccountStates.Active)
            .Select(u => u.Id)
            .ToArrayAsync(cancellationToken);
        foreach (var adminId in adminIds)
        {
            db.Set<Notification>().Add(new Notification
            {
                Id = "ntf_" + Guid.NewGuid().ToString("N")[..16],
                RecipientUserId = adminId,
                Category = "Verification",
                Title = $"New Verification Submission: {org.TradingName}",
                Body = $"{org.LegalName} submitted verification evidence v{existingCount + 1} for {requestedTier}.",
                SourceEntityType = "VerificationRequest",
                SourceEntityId = entity.Id,
                DeepLinkRoute = "/admin/verification",
                IsRead = false,
                CreatedAt = now
            });
        }

        await db.SaveChangesAsync(cancellationToken);

        return Results.Created(
            $"/v1/contractor/company/verification-submissions/{entity.Id}",
            MapContractorVerificationResponse(entity, org, user, existingCount + 1, []));
    }

    private static async Task<IResult> ResubmitVerificationCorrections(
        string submissionId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var (_, org, _, error) = await ResolveContractorOrganisationAsync(http, db, cancellationToken);
        if (error is not null || org is null) return error!;

        var parentExists = await db.Set<VerificationRequest>()
            .AsNoTracking()
            .AnyAsync(v => v.Id == submissionId && v.OrgId == org.Id, cancellationToken);
        if (!parentExists)
        {
            return ProblemResult("not-found", http.TraceIdentifier);
        }

        return await SubmitVerification(http, db, cancellationToken);
    }

    private static async Task<IResult> GetCompanyAiVault(
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var (_, org, _, error) = await ResolveContractorOrganisationAsync(http, db, cancellationToken);
        if (error is not null || org is null) return error!;

        var now = DateTimeOffset.UtcNow;
        var vault = await EnsureVaultAsync(db, org.Id, now, cancellationToken);
        var docs = await db.Set<CompanyAiKnowledgeDoc>()
            .AsNoTracking()
            .Where(d => d.OrgId == org.Id && d.VaultId == vault.Id)
            .OrderByDescending(d => d.CreatedAt)
            .ToArrayAsync(cancellationToken);

        var latestAuditSnapshot = await db.Set<AuditLogEvent>()
            .AsNoTracking()
            .Where(a => a.EntityType == "CompanyAiVault" && a.EntityId == vault.Id && a.AfterSnapshotJson != null)
            .OrderByDescending(a => a.OccurredAt)
            .Select(a => a.AfterSnapshotJson)
            .FirstOrDefaultAsync(cancellationToken);

        return Results.Ok(MapVaultProfileDto(vault, org.Id, docs, latestAuditSnapshot));
    }

    private static async Task<IResult> SaveCompanyAiVaultConfig(
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var (actor, org, _, error) = await ResolveContractorOrganisationAsync(http, db, cancellationToken);
        if (error is not null || actor is null || org is null) return error!;

        var (ok, req) = await ReadJsonAsync<CompanyAiVaultConfigRequest>(http.Request, cancellationToken);
        if (!ok || req is null)
        {
            return ProblemResult("invalid-metadata", http.TraceIdentifier);
        }

        var now = DateTimeOffset.UtcNow;
        var vault = await EnsureVaultAsync(db, org.Id, now, cancellationToken);

        var configJson = JsonSerializer.Serialize(new
        {
            isConfigured = true,
            pricingStyle = string.IsNullOrWhiteSpace(req.PricingStyle) ? "Balanced" : req.PricingStyle.Trim(),
            baseRatePerSqFtLkr = req.BaseRatePerSqFtLkr ?? 7200,
            targetProfitMarginPct = req.TargetProfitMarginPct ?? 12,
            overheadPct = req.OverheadPct ?? 8,
            masonDailyRateLkr = req.MasonDailyRateLkr ?? 4400,
            helperDailyRateLkr = req.HelperDailyRateLkr ?? 2950,
            preferredFinishBrands = req.PreferredFinishBrands ?? string.Empty,
            warrantyMonths = req.WarrantyMonths ?? 12,
            standardInclusions = req.StandardInclusions ?? [],
            standardExclusions = req.StandardExclusions ?? [],
            costNotes = req.CostNotes ?? string.Empty
        }, Json);

        // Persist company vault tuning safely inside ChunkingStrategy + UpdatedAt without dropping schema compatibility
        vault.VaultName = $"Vault|{req.PricingStyle ?? "Balanced"}|{req.BaseRatePerSqFtLkr ?? 7200}|{req.TargetProfitMarginPct ?? 12}|{req.OverheadPct ?? 8}|{req.MasonDailyRateLkr ?? 4400}|{req.HelperDailyRateLkr ?? 2950}|{req.WarrantyMonths ?? 12}";
        if (vault.VaultName.Length > 150) vault.VaultName = vault.VaultName[..150];
        vault.UpdatedAt = now;

        db.Set<AuditLogEvent>().Add(new AuditLogEvent
        {
            Id = "aud_" + Guid.NewGuid().ToString("N"),
            EntityType = "CompanyAiVault",
            EntityId = vault.Id,
            ActionType = "CompanyAiVaultConfigured",
            ActorUserId = actor.UserId,
            ActorRole = actor.Role.ToString(),
            ActorOrgId = org.Id,
            AfterSnapshotJson = configJson,
            Summary = "Updated Company AI Vault configuration.",
            OccurredAt = now,
            RequestId = http.TraceIdentifier
        });

        await db.SaveChangesAsync(cancellationToken);

        return Results.Ok(new
        {
            success = true,
            message = "Company AI Vault profile persisted in PostgreSQL.",
            vaultId = vault.Id,
            orgId = org.Id
        });
    }

    private static async Task<IResult> ListCompanyAiVaultDocs(
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var (_, org, _, error) = await ResolveContractorOrganisationAsync(http, db, cancellationToken);
        if (error is not null || org is null) return error!;

        var docs = await db.Set<CompanyAiKnowledgeDoc>()
            .AsNoTracking()
            .Where(d => d.OrgId == org.Id)
            .OrderByDescending(d => d.CreatedAt)
            .ToArrayAsync(cancellationToken);

        return Results.Ok(new { items = docs.Select(MapVaultDocDto).ToArray() });
    }

    private static async Task<IResult> UploadCompanyAiVaultDoc(
        HttpContext http,
        BuildZyncDbContext db,
        BuildZync.Application.Features.CompanyVault.IVaultDocumentChunker chunker,
        BuildZync.Application.Features.CompanyVault.IVaultEmbeddingProvider embeddingProvider,
        BuildZync.Infrastructure.Persistence.CompanyVault.EfVaultChunkStore chunkStore,
        CancellationToken cancellationToken)
    {
        var (actor, org, user, error) = await ResolveContractorOrganisationAsync(http, db, cancellationToken);
        if (error is not null || actor is null || org is null || user is null) return error!;

        var (ok, req) = await ReadJsonAsync<CompanyAiVaultDocCreateRequest>(http.Request, cancellationToken);
        if (!ok || req is null)
        {
            return ProblemResult("invalid-metadata", http.TraceIdentifier, "Invalid knowledge document payload.");
        }

        var title = (!string.IsNullOrWhiteSpace(req.DocumentTitle) ? req.DocumentTitle : req.Title)?.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            return ProblemResult("invalid-metadata", http.TraceIdentifier, "Document title is required.");
        }

        var allowedDocTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "PastBOQ",
            "SafetyManual",
            "TechnicalSpec",
            "SupplierDirectory",
            "ContractTemplate"
        };
        var allowedMimeTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "application/pdf",
            "text/plain",
            "application/vnd.ms-excel"
        };
        var rawDocType = string.IsNullOrWhiteSpace(req.DocType) ? "PastBOQ" : req.DocType.Trim();
        var mappedDocType = allowedDocTypes.Contains(rawDocType)
            ? rawDocType
            : rawDocType switch
            {
                "SupplierRateCard" => "SupplierDirectory",
                "LabourCostSheet" => "PastBOQ",
                "StandardTerms" => "ContractTemplate",
                _ => "PastBOQ"
            };
        var mime = string.IsNullOrWhiteSpace(req.MimeType) ? "application/pdf" : req.MimeType.Trim();
        if (!allowedMimeTypes.Contains(mime))
        {
            mime = "application/pdf";
        }

        var now = DateTimeOffset.UtcNow;
        var vault = await EnsureVaultAsync(db, org.Id, now, cancellationToken);

        string? assetId = req.FileAssetId?.Trim();
        var linkedToPresignedAsset = !string.IsNullOrWhiteSpace(assetId);
        if (linkedToPresignedAsset)
        {
            var ownedAsset = await db.Set<FileAsset>()
                .SingleOrDefaultAsync(
                    a => a.Id == assetId
                        && (a.OrgId == org.Id || a.UploadedByUserId == user.Id)
                        && (a.StorageState == "Active" || a.StorageState == "Stored"),
                    cancellationToken);
            if (ownedAsset is null)
            {
                return ProblemResult("not-found", http.TraceIdentifier, "File asset was not found for this contractor organisation.");
            }

            ownedAsset.OrgId ??= org.Id;
            ownedAsset.AccessClass = "ContractorPrivate";

            var duplicate = await db.Set<CompanyAiKnowledgeDoc>()
                .AsNoTracking()
                .AnyAsync(
                    d => d.OrgId == org.Id
                        && d.VaultId == vault.Id
                        && d.FileAssetId == assetId
                        && d.Status != VaultDocumentStates.Failed,
                    cancellationToken);
            if (duplicate)
            {
                return ProblemResult("duplicate-document", http.TraceIdentifier, "An active document for this file already exists.");
            }
        }
        else
        {
            assetId = "ast_vlt_" + Guid.NewGuid().ToString("N")[..16];
            var fileName = string.IsNullOrWhiteSpace(req.FileName) ? "knowledge-doc.pdf" : req.FileName.Trim();
            db.Set<FileAsset>().Add(new FileAsset
            {
                Id = assetId,
                OrgId = org.Id,
                UploadedByUserId = user.Id,
                ObjectKey = $"vault/{org.Id}/{assetId}/{fileName}",
                MimeType = mime,
                SizeBytes = Math.Max(1024, req.FileSizeBytes ?? 4096),
                Sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{org.Id}:{title}:{fileName}:{now.UtcTicks}"))).ToLowerInvariant(),
                AccessClass = "ContractorPrivate",
                StorageState = "Active",
                CreatedAt = now
            });
        }

        var doc = new CompanyAiKnowledgeDoc
        {
            Id = "cdoc_" + Guid.NewGuid().ToString("N"),
            VaultId = vault.Id,
            OrgId = org.Id,
            DocumentTitle = title,
            FileUrl = req.FileUrl?.Trim() ?? req.CustomNotes?.Trim() ?? (linkedToPresignedAsset ? $"/v1/files/{assetId}/download-url" : null),
            FileSizeBytes = Math.Max(1024, req.FileSizeBytes ?? 4096),
            MimeType = mime,
            DocType = mappedDocType,
            Status = VaultDocumentStates.Indexed,
            ChunkCount = 0,
            UploadedByUserId = user.Id,
            FileAssetId = assetId,
            CreatedAt = now
        };

        db.Set<CompanyAiKnowledgeDoc>().Add(doc);
        await db.SaveChangesAsync(cancellationToken);

        var indexableText = !string.IsNullOrWhiteSpace(req.CustomNotes)
            ? $"{title}\nCategory: {mappedDocType}\n{req.CustomNotes.Trim()}"
            : $"{title} ({mappedDocType})";
        var docVersion = BuildZync.Domain.Modules.Advisory.CompanyVaultRules.VersionOf(doc);
        var chunkCount = await chunkStore.IndexDocumentTextAsync(
            org.Id,
            vault.Id,
            doc.Id,
            docVersion,
            indexableText,
            chunker,
            embeddingProvider,
            cancellationToken);
        if (chunkCount != doc.ChunkCount)
        {
            doc.ChunkCount = chunkCount;
            await db.SaveChangesAsync(cancellationToken);
        }

        return Results.Created($"/v1/contractor/company/ai-vault/documents/{doc.Id}", MapVaultDocDto(doc));
    }

    private static async Task<IResult> DeleteCompanyAiVaultDoc(
        string documentId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var (_, org, _, error) = await ResolveContractorOrganisationAsync(http, db, cancellationToken);
        if (error is not null || org is null) return error!;

        var deleted = await db.Set<CompanyAiKnowledgeDoc>()
            .Where(d => d.Id == documentId && d.OrgId == org.Id)
            .ExecuteDeleteAsync(cancellationToken);

        return deleted == 0
            ? ProblemResult("not-found", http.TraceIdentifier)
            : Results.NoContent();
    }

    private static async Task<IResult> QueryCompanyAiVault(
        HttpContext http,
        CompanyVaultService vaultService,
        CancellationToken cancellationToken)
    {
        var resolved = await TenderSessionActor.ResolveAsync(http, cancellationToken);
        var (ok, req) = await ReadJsonAsync<CompanyVaultQueryRequest>(http.Request, cancellationToken);
        if (!ok || req is null)
        {
            return ProblemResult("invalid-metadata", http.TraceIdentifier);
        }

        var result = await vaultService.QueryAsync(
            resolved.Actor,
            new VaultQueryInput(req.Question, req.PermittedSourceIds, req.MaxCitations, req.ClientOrganisationId),
            cancellationToken);

        if (!result.Succeeded)
        {
            var problem = TenderProblemMapper.FromFailure(result.Failure, http.TraceIdentifier);
            return Results.Json(problem, statusCode: problem.Status, contentType: ApiProblem.MediaType);
        }

        return Results.Ok(result);
    }

    private static async Task<(ActorContext? Actor, Organisation? Org, User? User, IResult? Error)> ResolveContractorOrganisationAsync(
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken,
        bool asTracking = false)
    {
        var resolved = await TenderSessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null)
        {
            return (null, null, null, ProblemResult("unauthenticated", http.TraceIdentifier));
        }

        if (resolved.Actor.Role != ActorRole.ContractorPm)
        {
            return (null, null, null, ProblemResult("wrong-role", http.TraceIdentifier));
        }

        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == resolved.Actor.UserId, cancellationToken);
        if (user is null)
        {
            return (null, null, null, ProblemResult("unauthenticated", http.TraceIdentifier));
        }

        var orgQuery = asTracking ? db.Organisations : db.Organisations.AsNoTracking();
        Organisation? org = null;
        if (!string.IsNullOrWhiteSpace(user.OrganisationId))
        {
            org = await orgQuery.SingleOrDefaultAsync(o => o.Id == user.OrganisationId, cancellationToken);
        }

        org ??= await orgQuery.FirstOrDefaultAsync(o => o.OwnerPmUserId == user.Id, cancellationToken);
        if (org is null)
        {
            return (null, null, null, ProblemResult("not-found", http.TraceIdentifier, "Contractor organisation not found."));
        }

        return (resolved.Actor, org, user, null);
    }

    private static async Task<CompanyAiVault> EnsureVaultAsync(
        BuildZyncDbContext db,
        string orgId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var vault = await db.Set<CompanyAiVault>()
            .FirstOrDefaultAsync(v => v.OrgId == orgId && v.Status == "Active", cancellationToken);
        if (vault is not null)
        {
            return vault;
        }

        vault = new CompanyAiVault
        {
            Id = "vlt_" + orgId,
            OrgId = orgId,
            VaultName = "Vault|Balanced|7200|12|8|4400|2950|12",
            Status = "Active",
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Set<CompanyAiVault>().Add(vault);
        await db.SaveChangesAsync(cancellationToken);
        return vault;
    }

    private static object MapPortfolio(OrganisationPortfolioItem p) => new
    {
        id = p.Id,
        title = p.Title,
        category = p.Category,
        year = p.CompletionYear,
        size = p.SizeDescription,
        imageUrl = p.ImageUrl,
        description = p.Description ?? string.Empty
    };

    private static async Task<object[]> LoadVerifiedReviewsAsync(
        BuildZyncDbContext db,
        string orgId,
        CancellationToken cancellationToken)
    {
        var reviews = await db.Set<BuildZync.Domain.Modules.Commercial.ContractorReview>()
            .AsNoTracking()
            .Where(r => r.OrgId == orgId && r.IsPublic)
            .OrderByDescending(r => r.CreatedAt)
            .Take(25)
            .ToListAsync(cancellationToken);
        if (reviews.Count == 0)
        {
            return [];
        }

        var ownerIds = reviews.Select(r => r.OwnerUserId).Distinct().ToArray();
        var owners = await db.Users.AsNoTracking().Where(u => ownerIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);
        var projIds = reviews.Select(r => r.ProjectId).Distinct().ToArray();
        var projects = await db.Projects.AsNoTracking().Where(p => projIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Title, cancellationToken);

        return reviews.Select(r => (object)new
        {
            id = r.Id,
            ownerName = owners.TryGetValue(r.OwnerUserId, out var on) ? on : "Verified Owner",
            projectTitle = projects.TryGetValue(r.ProjectId, out var pt) ? pt : "Completed Project",
            rating = r.RatingOverall ?? 5,
            comment = r.ReviewText,
            title = r.ReviewTitle,
            createdAt = r.CreatedAt.ToString("yyyy-MM-dd")
        }).ToArray();
    }

    private static object MapOrganisationDto(Organisation org, object[] portfolio, object[]? verifiedReviews = null, User? ownerUser = null)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var effectiveTier = org.GetEffectiveVerificationTier(today);
        var isCidaActive = effectiveTier == ContractorVerificationTiers.CidaVerified;
        var isCidaExpired = org.IsCidaExpired(today);

        return new
        {
            id = org.Id,
            legalName = org.LegalName,
            tradingName = org.TradingName,
            businessRegNo = org.BusinessRegNo,
            cidaGrade = org.CidaGrade,
            cidaRegNo = org.CidaRegNo ?? string.Empty,
            cidaSpecialty = org.CidaSpecialty ?? string.Empty,
            cidaExpiresAt = (org.CidaExpiresAt ?? org.VerificationExpiresAt)?.ToString("yyyy-MM-dd"),
            ownerPmUserId = org.OwnerPmUserId,
            ownerFullName = ownerUser?.FullName ?? string.Empty,
            ownerEmail = ownerUser?.Email ?? string.Empty,
            ownerPhone = ownerUser?.Phone ?? string.Empty,
            ownerNicNumber = ownerUser?.NicNumber ?? string.Empty,
            isEmailVerified = ownerUser is not null && !string.IsNullOrWhiteSpace(ownerUser.Email) && string.Equals(ownerUser.AccountState, "Active", StringComparison.OrdinalIgnoreCase),
            locationSummary = org.LocationSummary,
            headOfficeAddress = org.HeadOfficeAddress,
            serviceCategories = org.ServiceCategories,
            serviceDistricts = org.ServiceDistricts,
            experienceYears = org.ExperienceYears,
            onTimeRatePct = org.OnTimeRatePct ?? 0,
            ratingAvg = org.RatingAvg ?? 0m,
            reviewCount = org.ReviewCount,
            bio = org.Bio ?? string.Empty,
            coverImageUrl = org.CoverImageUrl,
            completedBuildsCount = org.CompletedBuildsCount,
            portfolio,
            verifiedReviews = verifiedReviews ?? Array.Empty<object>(),
            verificationState = FormatDisplayVerificationState(org.VerificationState),
            verificationTier = ContractorVerificationTiers.Normalize(org.VerificationTier),
            effectiveVerificationTier = effectiveTier,
            isCidaActive,
            isCidaExpired,
            verifiedScopeLabel = isCidaExpired
                ? ContractorVerificationTiers.DefaultScopeLabel(ContractorVerificationTiers.BusinessVerified)
                : (!string.IsNullOrWhiteSpace(org.VerifiedScopeLabel)
                    ? org.VerifiedScopeLabel
                    : ContractorVerificationTiers.DefaultScopeLabel(effectiveTier, org.CidaGrade)),
            verificationExpiresAt = (org.CidaExpiresAt ?? org.VerificationExpiresAt)?.ToString("yyyy-MM-dd")
        };
    }

    private static object MapContractorVerificationResponse(
        VerificationRequest v,
        Organisation org,
        User applicant,
        int evidenceVersion,
        VerificationDecisionHistory[] decisions)
    {
        var parsedMeta = ParseChecklistState(v);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var effectiveTier = org.GetEffectiveVerificationTier(today);
        return new
        {
            id = v.Id,
            orgId = v.OrgId,
            companyName = org.LegalName,
            applicantName = applicant.FullName,
            applicantEmail = applicant.Email,
            applicantPhone = applicant.Phone ?? string.Empty,
            applicantNicNumber = applicant.NicNumber ?? string.Empty,
            businessRegNo = org.BusinessRegNo,
            cidaGrade = org.CidaGrade,
            cidaRegNo = org.CidaRegNo ?? string.Empty,
            cidaSpecialty = org.CidaSpecialty ?? string.Empty,
            cidaExpiresAt = (org.CidaExpiresAt ?? org.VerificationExpiresAt)?.ToString("yyyy-MM-dd"),
            accountStateSnapshot = applicant.AccountState,
            verificationState = FormatDisplayVerificationState(v.Status),
            requestedTier = parsedMeta.RequestedTier,
            currentTier = ContractorVerificationTiers.Normalize(org.VerificationTier),
            effectiveTier,
            isCidaExpired = org.IsCidaExpired(today),
            rejectionRationale = v.RejectionRationale,
            currentEvidenceVersion = parsedMeta.EvidenceVersion > 0 ? parsedMeta.EvidenceVersion : evidenceVersion,
            evidenceHistory = new[]
            {
                new
                {
                    version = parsedMeta.EvidenceVersion > 0 ? parsedMeta.EvidenceVersion : evidenceVersion,
                    uploadedAt = v.CreatedAt.ToString("O"),
                    files = parsedMeta.Files.Select(f => new
                    {
                        fileId = f.FileId,
                        docType = f.DocType,
                        fileName = f.FileName,
                        sizeLabel = f.SizeLabel
                    }).ToArray()
                }
            },
            checklist = parsedMeta.Checklist,
            decisionHistory = decisions.Select(d => new
            {
                id = d.Id,
                evidenceVersion = parsedMeta.EvidenceVersion > 0 ? parsedMeta.EvidenceVersion : evidenceVersion,
                decision = FormatDisplayVerificationState(d.ResultState),
                verifiedScope = org.VerifiedScopeLabel ?? string.Empty,
                expiresAt = (org.CidaExpiresAt ?? org.VerificationExpiresAt)?.ToString("yyyy-MM-dd"),
                reason = d.Reason ?? string.Empty,
                adminName = "Platform Admin",
                timestamp = d.DecidedAt.ToString("O")
            }).ToArray(),
            appealStatement = parsedMeta.AppealStatement ?? v.RejectionRationale,
            submittedAt = v.CreatedAt.ToString("O")
        };
    }

    private static object MapVaultDocDto(CompanyAiKnowledgeDoc doc) => new
    {
        id = doc.Id,
        orgId = doc.OrgId,
        title = doc.DocumentTitle,
        docType = doc.DocType,
        fileName = doc.DocumentTitle,
        sizeLabel = doc.FileSizeBytes >= 1024 * 1024
            ? $"{doc.FileSizeBytes / (1024.0 * 1024.0):0.0} MB"
            : $"{Math.Max(1, doc.FileSizeBytes / 1024)} KB",
        uploadedAt = doc.CreatedAt.ToString("O"),
        parsedSummary = doc.FileUrl ?? $"Indexed {doc.ChunkCount} chunks from {doc.DocType}.",
        isIndexed = string.Equals(doc.Status, VaultDocumentStates.Indexed, StringComparison.OrdinalIgnoreCase),
        status = doc.Status,
        fileAssetId = doc.FileAssetId,
        downloadUrl = !string.IsNullOrWhiteSpace(doc.FileAssetId) ? $"/v1/files/{doc.FileAssetId}/download-url" : null
    };

    private static object MapVaultProfileDto(
        CompanyAiVault vault,
        string orgId,
        CompanyAiKnowledgeDoc[] docs,
        string? latestSnapshotJson = null)
    {
        var parts = (vault.VaultName ?? string.Empty).Split('|');
        string style = parts.Length > 1 ? parts[1] : "Balanced";
        int baseRate = parts.Length > 2 && int.TryParse(parts[2], out var br) ? br : 7200;
        int margin = parts.Length > 3 && int.TryParse(parts[3], out var pm) ? pm : 12;
        int overhead = parts.Length > 4 && int.TryParse(parts[4], out var oh) ? oh : 8;
        int mason = parts.Length > 5 && int.TryParse(parts[5], out var ms) ? ms : 4400;
        int helper = parts.Length > 6 && int.TryParse(parts[6], out var hp) ? hp : 2950;
        int warranty = parts.Length > 7 && int.TryParse(parts[7], out var wr) ? wr : 12;
        var preferredBrands = string.Empty;
        var inclusions = Array.Empty<string>();
        var exclusions = Array.Empty<string>();
        var costNotes = string.Empty;
        var configured = false;

        if (!string.IsNullOrWhiteSpace(latestSnapshotJson))
        {
            configured = true;
            try
            {
                using var doc = JsonDocument.Parse(latestSnapshotJson);
                var root = doc.RootElement;
                if (root.TryGetProperty("preferredFinishBrands", out var pb) && pb.ValueKind == JsonValueKind.String)
                    preferredBrands = pb.GetString() ?? string.Empty;
                if (root.TryGetProperty("costNotes", out var cn) && cn.ValueKind == JsonValueKind.String)
                    costNotes = cn.GetString() ?? string.Empty;
                if (root.TryGetProperty("standardInclusions", out var si) && si.ValueKind == JsonValueKind.Array)
                    inclusions = si.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToArray();
                if (root.TryGetProperty("standardExclusions", out var se) && se.ValueKind == JsonValueKind.Array)
                    exclusions = se.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToArray();
            }
            catch (JsonException)
            {
            }
        }

        return new
        {
            orgId,
            vaultId = vault.Id,
            status = vault.Status,
            tokenBudget = vault.TokenBudgetMonthly,
            consumedTokens = vault.TokensConsumedCurrentMonth,
            isConfigured = configured || docs.Length > 0,
            pricingStyle = style,
            baseRatePerSqFtLkr = baseRate,
            targetProfitMarginPct = margin,
            overheadPct = overhead,
            masonDailyRateLkr = mason,
            helperDailyRateLkr = helper,
            preferredFinishBrands = preferredBrands,
            warrantyMonths = warranty,
            standardInclusions = inclusions,
            standardExclusions = exclusions,
            costNotes = costNotes,
            documents = docs.Select(MapVaultDocDto).ToArray(),
            lastTrainedAt = vault.UpdatedAt.ToString("O")
        };
    }

    internal static string FormatDisplayVerificationState(string raw) => raw switch
    {
        "PendingReview" => "Pending Review",
        "NeedsInformation" => "Needs Information",
        _ => raw
    };

    private static object[] DefaultChecklist() =>
    [
        new { code = "CHK-NIC-SELFIE", label = "NIC & Selfie Match", description = "Verify NIC front/back photos are clear and match the Selfie with NIC.", requiredForTiers = new[] { "IdentityVerified", "BusinessVerified", "CidaVerified" }, @checked = false, notes = "" },
        new { code = "CHK-IDENTITY-CONTACT", label = "Identity, Contact & Scope", description = "Confirm Full Name, NIC number, verified contact, and operating districts/categories.", requiredForTiers = new[] { "IdentityVerified", "BusinessVerified", "CidaVerified" }, @checked = false, notes = "" },
        new { code = "CHK-BR-MATCH", label = "Business Registration & Name Match", description = "Verify BR Certificate (Form 1 / Incorporation) and confirm owner/firm name matches NIC.", requiredForTiers = new[] { "BusinessVerified", "CidaVerified" }, @checked = false, notes = "" },
        new { code = "CHK-CIDA-ACTIVE", label = "CIDA Certificate Active & Expiry", description = "Confirm active CIDA certificate, firm name matches BR, and record Grade, Specialty & Expiry Date.", requiredForTiers = new[] { "CidaVerified" }, @checked = false, notes = "" }
    ];

    private sealed record ParsedVerificationMeta(
        int EvidenceVersion,
        string RequestedTier,
        string? AppealStatement,
        List<(string FileId, string DocType, string FileName, string SizeLabel)> Files,
        object[] Checklist);

    private static ParsedVerificationMeta ParseChecklistState(VerificationRequest v)
    {
        var files = new List<(string, string, string, string)>();
        var checklist = DefaultChecklist();
        int version = 1;
        string requestedTier = ContractorVerificationTiers.IdentityVerified;
        string? appeal = null;

        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(v.ChecklistState) ? "{}" : v.ChecklistState);
            var root = doc.RootElement;
            if (root.TryGetProperty("evidenceVersion", out var ev) && ev.TryGetInt32(out var parsedVer))
            {
                version = parsedVer;
            }
            if (root.TryGetProperty("requestedTier", out var rt) && rt.ValueKind == JsonValueKind.String)
            {
                var norm = ContractorVerificationTiers.Normalize(rt.GetString());
                if (norm != ContractorVerificationTiers.None) requestedTier = norm;
            }
            if (root.TryGetProperty("appealStatement", out var ap) && ap.ValueKind == JsonValueKind.String)
            {
                appeal = ap.GetString();
            }
            if (root.TryGetProperty("files", out var fl) && fl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in fl.EnumerateArray())
                {
                    files.Add((
                        item.TryGetProperty("fileId", out var fid) ? fid.GetString() ?? "verf_1" : "verf_1",
                        item.TryGetProperty("docType", out var dt) ? dt.GetString() ?? "Document" : "Document",
                        item.TryGetProperty("fileName", out var fn) ? fn.GetString() ?? "file.pdf" : "file.pdf",
                        item.TryGetProperty("sizeLabel", out var sl) ? sl.GetString() ?? "1.0 MB" : "1.0 MB"));
                }
            }
            if (root.TryGetProperty("checklist", out var cl) && cl.ValueKind == JsonValueKind.Array)
            {
                checklist = cl.EnumerateArray().Select(e => (object)JsonSerializer.Deserialize<Dictionary<string, object>>(e.GetRawText())!).ToArray();
            }
        }
        catch (JsonException)
        {
        }

        if (files.Count == 0)
        {
            if (!string.IsNullOrWhiteSpace(v.CidaCertificateFileUrl) && v.CidaCertificateFileUrl != "pending_upload")
                files.Add(("verf_cida", "CIDA Certificate", v.CidaCertificateFileUrl, "1.0 MB"));
            if (!string.IsNullOrWhiteSpace(v.BrnDocumentUrl) && v.BrnDocumentUrl != "pending_upload")
                files.Add(("verf_brn", "Business Registration", v.BrnDocumentUrl, "1.0 MB"));
        }

        return new ParsedVerificationMeta(version, requestedTier, appeal, files, checklist);
    }

    private static IResult ProblemResult(string? failure, string traceId, string? detail = null)
    {
        var problem = TenderProblemMapper.FromFailure(failure, traceId, detail);
        return Results.Json(problem, statusCode: problem.Status, contentType: ApiProblem.MediaType);
    }

    private static async Task<(bool Succeeded, T? Value)> ReadJsonAsync<T>(HttpRequest request, CancellationToken cancellationToken)
    {
        try
        {
            if (request.ContentLength is 0) return (true, default);
            using var reader = new StreamReader(request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
            var raw = await reader.ReadToEndAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(raw)) return (true, default);
            return (true, JsonSerializer.Deserialize<T>(raw, Json));
        }
        catch (JsonException)
        {
            return (false, default);
        }
    }
}
