using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using BuildZync.Api.Endpoints.Tender;
using BuildZync.Application.Abstractions;
using BuildZync.Application.Identity;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Api.Endpoints.Shared;

public sealed record PresignUploadRequest(
    string FileName,
    string MimeType,
    long SizeBytes,
    string? Category = null,
    string? ProjectId = null,
    string? AccessClass = null,
    string? Sha256 = null);

/// <summary>
/// Option 2 Direct Cloudflare R2 Presigned URL file endpoints + signed local dev fallback.
/// </summary>
public static partial class FileStorageEndpoints
{
    private static readonly Dictionary<string, string[]> AllowedMimeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["application/pdf"] = [".pdf"],
        ["application/msword"] = [".doc"],
        ["application/vnd.openxmlformats-officedocument.wordprocessingml.document"] = [".docx"],
        ["application/acad"] = [".dwg"],
        ["application/dxf"] = [".dxf"],
        ["application/vnd.ms-excel"] = [".xls", ".csv"],
        ["application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"] = [".xlsx"],
        ["text/plain"] = [".txt"],
        ["text/csv"] = [".csv"],
        ["image/png"] = [".png"],
        ["image/jpeg"] = [".jpg", ".jpeg"],
        ["image/webp"] = [".webp"],
        ["application/octet-stream"] = [".pdf", ".doc", ".docx", ".xls", ".xlsx", ".csv", ".txt", ".dwg", ".dxf"]
    };

    private static readonly HashSet<string> AllowedAccessClasses = new(StringComparer.Ordinal)
    {
        "ContractorPrivate",
        "OwnerShared",
        "ProjectPrivate",
        "VerificationEvidence",
        "ProfileAvatar"
    };

    private static readonly string PlaceholderSha256 = new('0', 64);

    [GeneratedRegex("[^a-zA-Z0-9._-]+", RegexOptions.Compiled)]
    private static partial Regex SafeFileNameChars();

    public static IEndpointRouteBuilder MapFileStorageEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var files = app.MapGroup("")
            .WithTags("Shared - File Storage")
            .RequireCors("BuildZyncSessionBrowser");

        files.MapGet("/v1/files/storage-status", GetStorageStatus)
            .RequireAuthorization();

        files.MapPost("/v1/files/presign-upload", PresignUpload)
            .RequireAuthorization();

        files.MapPost("/v1/files/uploads/{fileAssetId}/complete", CompleteUpload)
            .RequireAuthorization();

        files.MapGet("/v1/files/{fileAssetId}/download-url", GetDownloadUrl)
            .RequireAuthorization();

        // Active only when Cloudflare R2 credentials are unset (LocalDevObjectStore) with HMAC-signed URLs.
        files.MapPut("/v1/files/dev-upload/{fileAssetId}", HandleDevSignedUpload)
            .AllowAnonymous();

        files.MapGet("/v1/files/dev-download/{fileAssetId}", HandleDevSignedDownload)
            .AllowAnonymous();

        return app;
    }

    private static IResult GetStorageStatus(IObjectStorageService storage) =>
        Results.Ok(new
        {
            provider = storage.ProviderName,
            isRemoteR2Enabled = storage.IsRemotePresign,
            bucketConfigured = !string.IsNullOrWhiteSpace(storage.Options.BucketName),
            mode = "PresignedDirectUrl",
            maxPdfSizeBytes = storage.Options.MaxPdfSizeBytes,
            maxImageSizeBytes = storage.Options.MaxImageSizeBytes
        });

    private static async Task<IResult> PresignUpload(
        PresignUploadRequest? req,
        HttpContext http,
        BuildZyncDbContext db,
        IObjectStorageService storage,
        CancellationToken ct)
    {
        var resolved = await TenderSessionActor.ResolveAsync(http, ct);
        if (!resolved.Authenticated || resolved.Actor is null)
        {
            return Results.Unauthorized();
        }

        var actor = resolved.Actor;
        if (req is null || string.IsNullOrWhiteSpace(req.FileName) || req.SizeBytes <= 0)
        {
            return Results.BadRequest(new { error = "Valid fileName, mimeType, and positive sizeBytes are required." });
        }

        var rawMime = string.IsNullOrWhiteSpace(req.MimeType) ? "application/pdf" : req.MimeType.Trim().ToLowerInvariant();
        var cleanName = SanitizeFileName(req.FileName);
        var ext = Path.GetExtension(cleanName);
        if (!AllowedMimeExtensions.TryGetValue(rawMime, out var validExts) || !validExts.Contains(ext, StringComparer.OrdinalIgnoreCase))
        {
            return Results.BadRequest(new { error = $"Unsupported mimeType/extension pair ({rawMime}, {ext})." });
        }

        var normalizedMime = rawMime == "application/octet-stream" && ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase)
            ? "application/pdf"
            : rawMime;

        var isImage = normalizedMime.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
        var maxBytes = isImage ? storage.Options.MaxImageSizeBytes : storage.Options.MaxPdfSizeBytes;
        if (req.SizeBytes > maxBytes)
        {
            return Results.BadRequest(new { error = $"File exceeds max limit of {maxBytes} bytes." });
        }

        string? projectId = string.IsNullOrWhiteSpace(req.ProjectId) ? null : req.ProjectId.Trim();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == actor.UserId, ct);
        var orgId = user?.OrganisationId;
        if (string.IsNullOrWhiteSpace(orgId) && actor.Role is ActorRole.ContractorPm or ActorRole.SiteSupervisor)
        {
            orgId = await db.Organisations.AsNoTracking()
                .Where(o => o.OwnerPmUserId == actor.UserId)
                .Select(o => o.Id)
                .FirstOrDefaultAsync(ct);
        }

        if (projectId is not null)
        {
            var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId, ct);
            if (project is null)
            {
                return Results.NotFound(new { error = "Project not found." });
            }

            var allowed = actor.Role switch
            {
                ActorRole.PlatformAdmin => actor.MfaVerified,
                ActorRole.Owner => string.Equals(project.OwnerUserId, actor.UserId, StringComparison.Ordinal),
                ActorRole.ContractorPm => !string.IsNullOrWhiteSpace(orgId)
                    && (string.Equals(project.AwardedContractorOrgId, orgId, StringComparison.Ordinal)
                        || await db.Set<BuildZync.Domain.Modules.Tender.Agreement>().AsNoTracking()
                            .AnyAsync(a => a.ProjectId == projectId && a.OrgId == orgId && a.Status != "Cancelled" && a.Status != "Superseded", ct)
                        || await db.Set<BuildZync.Domain.Modules.Tender.TenderInvitation>().AsNoTracking()
                            .AnyAsync(i => i.ProjectId == projectId && i.OrgId == orgId && i.Status != "Cancelled" && i.Status != "Declined", ct)),
                ActorRole.SiteSupervisor => !string.IsNullOrWhiteSpace(orgId)
                    && string.Equals(project.AwardedContractorOrgId, orgId, StringComparison.Ordinal)
                    && await db.Set<StaffAssignment>().AsNoTracking()
                        .AnyAsync(s => s.ProjectId == projectId && s.UserId == actor.UserId && s.IsActive && s.RevokedAt == null, ct),
                _ => false
            };

            if (!allowed)
            {
                return Results.Forbid();
            }
        }

        var accessClass = ResolveAccessClass(req.AccessClass, req.Category, actor.Role);
        var categorySlug = SlugifySegment(req.Category ?? "documents", "documents");
        var assetId = "ast_" + Guid.NewGuid().ToString("N")[..24];
        var scopePrefix = projectId is not null
            ? $"projects/{projectId}"
            : !string.IsNullOrWhiteSpace(orgId)
                ? $"orgs/{orgId}"
                : $"users/{actor.UserId}";

        var objectKey = $"{scopePrefix}/{categorySlug}/{assetId}/{cleanName}";
        var normalizedSha = !string.IsNullOrWhiteSpace(req.Sha256) && req.Sha256.Trim().Length == 64
            ? req.Sha256.Trim().ToLowerInvariant()
            : PlaceholderSha256;

        var asset = new FileAsset
        {
            Id = assetId,
            ProjectId = projectId,
            OrgId = orgId,
            UploadedByUserId = actor.UserId,
            ObjectKey = objectKey,
            MimeType = normalizedMime,
            SizeBytes = req.SizeBytes,
            Sha256 = normalizedSha,
            AccessClass = accessClass,
            StorageState = "PendingUpload",
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.Set<FileAsset>().Add(asset);
        await db.SaveChangesAsync(ct);

        var expiry = TimeSpan.FromSeconds(Math.Clamp(storage.Options.PresignUploadExpirySeconds, 60, 3600));
        var presigned = await storage.CreatePresignedUploadAsync(
            new PresignedUploadRequest(asset.Id, asset.ObjectKey, asset.MimeType, asset.SizeBytes, expiry),
            ct);

        return Results.Created($"/v1/files/{asset.Id}", new
        {
            fileAssetId = asset.Id,
            uploadMethod = presigned.UploadMethod,
            uploadUrl = presigned.UploadUrl,
            completeUrl = $"/v1/files/uploads/{asset.Id}/complete",
            requiredHeaders = presigned.RequiredHeaders,
            expiresAtUtc = presigned.ExpiresAtUtc,
            maxSizeBytes = maxBytes,
            storageProvider = presigned.ProviderName
        });
    }

    private static async Task<IResult> CompleteUpload(
        string fileAssetId,
        HttpContext http,
        BuildZyncDbContext db,
        IObjectStorageService storage,
        CancellationToken ct)
    {
        var resolved = await TenderSessionActor.ResolveAsync(http, ct);
        if (!resolved.Authenticated || resolved.Actor is null)
        {
            return Results.Unauthorized();
        }

        var asset = await db.Set<FileAsset>().FirstOrDefaultAsync(a => a.Id == fileAssetId, ct);
        if (asset is null)
        {
            return Results.NotFound(new { error = "File asset not found." });
        }

        if (!string.Equals(asset.UploadedByUserId, resolved.Actor.UserId, StringComparison.Ordinal))
        {
            return Results.Forbid();
        }

        if (string.Equals(asset.StorageState, "Active", StringComparison.Ordinal))
        {
            return Results.Ok(new
            {
                fileAssetId = asset.Id,
                storageState = asset.StorageState,
                mimeType = asset.MimeType,
                sizeBytes = asset.SizeBytes,
                sha256 = asset.Sha256,
                downloadUrlEndpoint = $"/v1/files/{asset.Id}/download-url"
            });
        }

        var isImage = asset.MimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
        var maxBytes = isImage ? storage.Options.MaxImageSizeBytes : storage.Options.MaxPdfSizeBytes;

        var inspection = await storage.VerifyAndInspectObjectAsync(asset.ObjectKey, asset.MimeType, maxBytes, ct);
        if (!inspection.Exists || !inspection.PdfHeaderValid)
        {
            if (inspection.Exists)
            {
                await storage.DeleteObjectAsync(asset.ObjectKey, ct);
                asset.StorageState = "Rejected";
                await db.SaveChangesAsync(ct);
            }

            return Results.BadRequest(new
            {
                title = "Upload verification failed",
                status = StatusCodes.Status400BadRequest,
                detail = inspection.FailureReason ?? "File verification failed."
            });
        }

        asset.SizeBytes = inspection.SizeBytes;
        if (!string.IsNullOrWhiteSpace(inspection.Sha256Hex))
        {
            asset.Sha256 = inspection.Sha256Hex;
        }
        asset.StorageState = "Active";
        await db.SaveChangesAsync(ct);

        return Results.Ok(new
        {
            fileAssetId = asset.Id,
            storageState = asset.StorageState,
            mimeType = asset.MimeType,
            sizeBytes = asset.SizeBytes,
            sha256 = asset.Sha256,
            downloadUrlEndpoint = $"/v1/files/{asset.Id}/download-url"
        });
    }

    private static async Task<IResult> GetDownloadUrl(
        string fileAssetId,
        HttpContext http,
        BuildZyncDbContext db,
        IObjectStorageService storage,
        CancellationToken ct)
    {
        var resolved = await TenderSessionActor.ResolveAsync(http, ct);
        if (!resolved.Authenticated || resolved.Actor is null)
        {
            return Results.Unauthorized();
        }

        var actor = resolved.Actor;
        var asset = await db.Set<FileAsset>().AsNoTracking().FirstOrDefaultAsync(a => a.Id == fileAssetId, ct);
        if (asset is null || asset.StorageState is not ("Active" or "Stored"))
        {
            return Results.NotFound(new { error = "Active file asset not found." });
        }

        if (!await CanReadAssetAsync(actor, asset, db, ct))
        {
            return Results.Forbid();
        }

        var inline = !string.Equals(http.Request.Query["inline"], "false", StringComparison.OrdinalIgnoreCase);
        var fileName = asset.ObjectKey.Split('/').LastOrDefault() ?? $"{asset.Id}.pdf";
        var expiry = TimeSpan.FromSeconds(Math.Clamp(storage.Options.PresignDownloadExpirySeconds, 60, 1800));

        var presigned = await storage.CreatePresignedDownloadAsync(
            new PresignedDownloadRequest(asset.Id, asset.ObjectKey, fileName, asset.MimeType, inline, expiry),
            ct);

        return Results.Ok(new
        {
            fileAssetId = asset.Id,
            fileName,
            mimeType = asset.MimeType,
            sizeBytes = asset.SizeBytes,
            downloadUrl = presigned.DownloadUrl,
            expiresAtUtc = presigned.ExpiresAtUtc,
            storageProvider = presigned.ProviderName
        });
    }

    private static async Task<IResult> HandleDevSignedUpload(
        string fileAssetId,
        HttpContext http,
        BuildZyncDbContext db,
        IObjectStorageService storage,
        CancellationToken ct)
    {
        if (storage.IsRemotePresign)
        {
            return Results.NotFound();
        }

        if (!TryValidateSignedQuery(http, storage, fileAssetId, "put"))
        {
            return Results.Forbid();
        }

        var asset = await db.Set<FileAsset>().AsNoTracking().FirstOrDefaultAsync(a => a.Id == fileAssetId, ct);
        if (asset is null || !string.Equals(asset.StorageState, "PendingUpload", StringComparison.Ordinal))
        {
            return Results.NotFound(new { error = "Pending upload slot not found." });
        }

        var isImage = asset.MimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
        var maxBytes = isImage ? storage.Options.MaxImageSizeBytes : storage.Options.MaxPdfSizeBytes;

        await using var ms = new MemoryStream();
        await http.Request.Body.CopyToAsync(ms, ct);
        if (ms.Length > maxBytes)
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        await storage.PutBytesAsync(asset.ObjectKey, ms.ToArray(), asset.MimeType, ct);
        return Results.Ok(new { uploaded = true, sizeBytes = ms.Length });
    }

    private static async Task<IResult> HandleDevSignedDownload(
        string fileAssetId,
        HttpContext http,
        BuildZyncDbContext db,
        IObjectStorageService storage,
        CancellationToken ct)
    {
        if (storage.IsRemotePresign)
        {
            return Results.NotFound();
        }

        if (!TryValidateSignedQuery(http, storage, fileAssetId, "get"))
        {
            return Results.Forbid();
        }

        var asset = await db.Set<FileAsset>().AsNoTracking().FirstOrDefaultAsync(a => a.Id == fileAssetId, ct);
        if (asset is null || asset.StorageState is not ("Active" or "Stored"))
        {
            return Results.NotFound();
        }

        var bytes = await storage.TryReadBytesAsync(asset.ObjectKey, ct);
        if (bytes is null)
        {
            return Results.NotFound();
        }

        var inline = !string.Equals(http.Request.Query["disposition"], "attachment", StringComparison.OrdinalIgnoreCase);
        var fallbackName = asset.ObjectKey.Split('/').LastOrDefault() ?? $"{asset.Id}.pdf";
        var requestedName = http.Request.Query["filename"].FirstOrDefault();
        var downloadName = string.IsNullOrWhiteSpace(requestedName) ? fallbackName : Path.GetFileName(requestedName);

        http.Response.Headers.ContentDisposition = inline
            ? $"inline; filename=\"{SanitizeFileName(downloadName)}\""
            : $"attachment; filename=\"{SanitizeFileName(downloadName)}\"";

        return Results.File(bytes, asset.MimeType);
    }

    internal static async Task<bool> CanReadAssetAsync(
        ActorContext actor,
        FileAsset asset,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        if (string.Equals(asset.AccessClass, "ProfileAvatar", StringComparison.Ordinal)
            && string.Equals(asset.UploadedByUserId, actor.UserId, StringComparison.Ordinal))
        {
            return actor.Role != ActorRole.PlatformAdmin || actor.MfaVerified;
        }
        if (actor.Role == ActorRole.PlatformAdmin)
        {
            return actor.MfaVerified && (asset.AccessClass is "VerificationEvidence" or "AdminReview"
                || string.Equals(asset.UploadedByUserId, actor.UserId, StringComparison.Ordinal));
        }

        if (actor.Role == ActorRole.Owner)
        {
            if (string.IsNullOrWhiteSpace(asset.ProjectId))
            {
                return string.Equals(asset.UploadedByUserId, actor.UserId, StringComparison.Ordinal);
            }

            var ownsProject = await db.Projects.AsNoTracking()
                .AnyAsync(p => p.Id == asset.ProjectId && p.OwnerUserId == actor.UserId, ct);
            if (!ownsProject) return false;

            if (string.Equals(asset.UploadedByUserId, actor.UserId, StringComparison.Ordinal)
                || asset.AccessClass is "OwnerShared" or "ProjectPrivate" or "OwnerPublished")
            {
                return true;
            }

            return await db.Set<DocumentRevision>().AsNoTracking()
                .AnyAsync(r => r.FileAssetId == asset.Id && r.ProjectId == asset.ProjectId && r.PublicationState == "Published", ct);
        }

        if (actor.Role is ActorRole.ContractorPm or ActorRole.SiteSupervisor)
        {
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == actor.UserId, ct);
            var activeMemberOrgIds = await db.Set<OrganisationMembership>().AsNoTracking()
                .Where(m => m.UserId == actor.UserId && m.Status == "Active" && m.RevokedAt == null)
                .Select(m => m.OrgId)
                .ToListAsync(ct);

            var orgId = activeMemberOrgIds.FirstOrDefault() ?? user?.OrganisationId;
            if (string.IsNullOrWhiteSpace(orgId))
            {
                orgId = await db.Organisations.AsNoTracking()
                    .Where(o => o.OwnerPmUserId == actor.UserId)
                    .Select(o => o.Id)
                    .FirstOrDefaultAsync(ct);
            }

            if (string.IsNullOrWhiteSpace(orgId)) return false;

            var isOwnOrgAsset = string.Equals(asset.OrgId, orgId, StringComparison.Ordinal);
            var isAwardedProject = !string.IsNullOrWhiteSpace(asset.ProjectId)
                && await db.Projects.AsNoTracking()
                    .AnyAsync(p => p.Id == asset.ProjectId && p.AwardedContractorOrgId == orgId, ct);

            // Pre-award & post-award: allow ContractorPm to read tender attachments explicitly shared via unrevoked TenderInvitationDocument
            var isSharedTenderDoc = actor.Role == ActorRole.ContractorPm
                && await db.Set<BuildZync.Domain.Modules.Tender.TenderInvitationDocument>().AsNoTracking()
                    .Where(d => d.RevokedAt == null)
                    .Join(
                        db.Set<BuildZync.Domain.Modules.Projects.ProjectAttachment>().AsNoTracking()
                            .Where(a => a.FileAssetId == asset.Id),
                        d => d.ProjectAttachmentId,
                        a => a.Id,
                        (d, _) => d.TenderInvitationId)
                    .Join(
                        db.Set<BuildZync.Domain.Modules.Tender.TenderInvitation>().AsNoTracking()
                            .Where(i => i.OrgId == orgId && i.Status != "Cancelled" && i.Status != "Declined"),
                        invId => invId,
                        i => i.Id,
                        (_, i) => i.Id)
                    .AnyAsync(ct);

            if (!isOwnOrgAsset && !isAwardedProject && !isSharedTenderDoc) return false;

            if (actor.Role == ActorRole.ContractorPm)
            {
                if (isOwnOrgAsset || isSharedTenderDoc || string.Equals(asset.UploadedByUserId, actor.UserId, StringComparison.Ordinal))
                {
                    return true;
                }

                // For awarded projects, prevent reading unshared owner-private files (Workflow T06 §9)
                // Allow DocumentRevision assets and Owner payment receipt slips attached to project claims.
                if (string.Equals(asset.AccessClass, "ProjectPrivate", StringComparison.Ordinal))
                {
                    var inDocRev = await db.Set<DocumentRevision>().AsNoTracking()
                        .AnyAsync(r => r.FileAssetId == asset.Id && r.ProjectId == asset.ProjectId, ct);
                    if (inDocRev) return true;

                    return await db.Set<ExternalPaymentRecord>().AsNoTracking()
                        .AnyAsync(p => p.SlipFileAssetId == asset.Id && p.ProjectId == asset.ProjectId, ct);
                }

                return true;
            }

            if (asset.ObjectKey.StartsWith("vault/", StringComparison.OrdinalIgnoreCase)
                || asset.ObjectKey.Contains("/vault/", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(asset.ProjectId))
            {
                if (!string.Equals(asset.UploadedByUserId, actor.UserId, StringComparison.Ordinal))
                {
                    return false;
                }
            }
            else
            {
                var hasActiveAssignment = await db.Set<StaffAssignment>().AsNoTracking()
                    .AnyAsync(s => s.ProjectId == asset.ProjectId && s.UserId == actor.UserId && s.IsActive && s.RevokedAt == null, ct);
                if (!hasActiveAssignment)
                {
                    return false;
                }
            }

            if (string.Equals(asset.AccessClass, "ContractorPrivate", StringComparison.Ordinal)
                && !string.Equals(asset.UploadedByUserId, actor.UserId, StringComparison.Ordinal))
            {
                return false;
            }

            var isCommercialDoc = await db.Set<DocumentRevision>().AsNoTracking()
                .Where(r => r.FileAssetId == asset.Id)
                .Join(
                    db.Set<ProjectDocument>().AsNoTracking(),
                    r => r.DocumentId,
                    d => d.Id,
                    (_, d) => d.Category)
                .AnyAsync(cat => cat != "Architectural" && cat != "Structural" && cat != "MEP", ct);

            return !isCommercialDoc;
        }

        return false;
    }

    private static bool TryValidateSignedQuery(HttpContext http, IObjectStorageService storage, string fileAssetId, string op)
    {
        var expRaw = http.Request.Query["exp"].FirstOrDefault();
        var sig = http.Request.Query["sig"].FirstOrDefault();
        return long.TryParse(expRaw, out var exp) && !string.IsNullOrWhiteSpace(sig) && storage.ValidateSignedLocalToken(fileAssetId, op, exp, sig);
    }

    private static string ResolveAccessClass(string? requested, string? category, ActorRole role)
    {
        if (!string.IsNullOrWhiteSpace(requested) && AllowedAccessClasses.Contains(requested.Trim()))
        {
            return requested.Trim();
        }

        if (string.Equals(category, "Verification", StringComparison.OrdinalIgnoreCase)
            || string.Equals(category, "VerificationEvidence", StringComparison.OrdinalIgnoreCase))
        {
            return "VerificationEvidence";
        }

        return role == ActorRole.Owner ? "ProjectPrivate" : "ContractorPrivate";
    }

    private static string SanitizeFileName(string raw)
    {
        var baseName = Path.GetFileName(raw ?? "document.pdf").Trim();
        var cleaned = SafeFileNameChars().Replace(baseName, "_").Trim('_');
        return string.IsNullOrWhiteSpace(cleaned) ? "document.pdf" : (cleaned.Length > 100 ? cleaned[^100..] : cleaned);
    }

    private static string SlugifySegment(string raw, string fallback)
    {
        var cleaned = SafeFileNameChars().Replace(raw.Trim().ToLowerInvariant(), "-").Trim('-', '.');
        return string.IsNullOrWhiteSpace(cleaned) ? fallback : (cleaned.Length > 40 ? cleaned[..40] : cleaned);
    }
}
