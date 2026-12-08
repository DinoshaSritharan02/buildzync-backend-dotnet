using System.Text.Json;
using BuildZync.Application.Abstractions;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;
using BuildZync.Infrastructure.Persistence;
using BuildZync.Infrastructure.Workers;
using BuildZync.Application.Features.AdminGovernance;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Api.Endpoints.AdminGovernance;

public sealed record AdminChecklistUpdateInput(
    string Code,
    bool Checked,
    string Notes,
    int ExpectedRowVersion);

public sealed record AdminVerificationDecisionInput(
    string Decision,
    string Reason,
    int ExpectedRowVersion,
    string? VerifiedScope = null,
    string? ExpiresAtUtc = null);

/// <summary>
/// Real PostgreSQL-backed Platform Admin endpoints for M2 tender metadata overview,
/// contractor verification case review/decision, and immutable audit log retrieval.
/// </summary>
public static class AdminVerificationAndAuditEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapAdminVerificationAndAuditEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var admin = app.MapGroup("")
            .WithTags("Admin - Verification & Audit")
            .RequireCors("BuildZyncSessionBrowser");

        admin.MapGet("/v1/admin/tenders", ListAdminTendersMetadata);

        admin.MapGet("/v1/admin/verification-submissions", ListVerificationSubmissions);
        admin.MapGet("/v1/admin/verification-submissions/{submissionId}", GetVerificationSubmission);
        admin.MapPatch("/v1/admin/verification-submissions/{submissionId}/checklist", UpdateVerificationChecklist);
        admin.MapPost("/v1/admin/verification-submissions/{submissionId}/decision", DecideVerificationSubmission);
        admin.MapGet("/v1/admin/verification-submissions/{submissionId}/evidence/{fileId}/preview", PreviewVerificationEvidence);

        admin.MapGet("/v1/admin/audit-logs", ListAuditLogs);
        admin.MapGet("/v1/admin/audit-logs/{auditEventId}", GetAuditLogById);

        return app;
    }

    private static async Task<IResult> ListAdminTendersMetadata(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var cleanup = httpContext.RequestServices.GetService<ExpiredTenderCleanupService>();
        if (cleanup is not null)
        {
            await cleanup.PurgeExpiredTendersAsync(cancellationToken: cancellationToken);
        }

        var districtFilter = httpContext.Request.Query["district"].FirstOrDefault()?.Trim();
        var statusFilter = httpContext.Request.Query["status"].FirstOrDefault()?.Trim();

        // ADM-PRIV-01: metadata-only query; never exposes quote prices, blind budgets, or confidential attachments.
        var rounds = await db.Set<TenderRound>()
            .AsNoTracking()
            .Join(
                db.Projects.AsNoTracking(),
                r => r.ProjectId,
                p => p.Id,
                (r, p) => new { Round = r, Project = p })
            .Where(x => (string.IsNullOrEmpty(districtFilter) || x.Project.District == districtFilter)
                && (string.IsNullOrEmpty(statusFilter) || x.Round.Status == statusFilter))
            .OrderByDescending(x => x.Round.CreatedAt)
            .Take(200)
            .ToListAsync(cancellationToken);

        var roundIds = rounds.Select(x => x.Round.Id).ToArray();
        var invitations = await db.Set<TenderInvitation>()
            .AsNoTracking()
            .Where(i => roundIds.Contains(i.TenderRoundId))
            .GroupBy(i => i.TenderRoundId)
            .Select(g => new { RoundId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.RoundId, x => x.Count, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var items = rounds.Select(x => new
        {
            tenderRoundId = x.Round.Id,
            projectId = x.Project.Id,
            district = x.Project.District,
            mode = x.Round.Kind,
            status = x.Round.Status,
            invitationCount = invitations.TryGetValue(x.Round.Id, out var c) ? c : 0,
            ageDays = Math.Max(0, (int)(now - x.Round.CreatedAt).TotalDays),
            createdAtUtc = x.Round.CreatedAt.ToString("O")
        }).ToArray();

        return Results.Ok(new { items, totalCount = items.Length });
    }

    private static async Task<IResult> ListVerificationSubmissions(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var cleanup = httpContext.RequestServices.GetService<ExpiredTenderCleanupService>();
        if (cleanup is not null)
        {
            await cleanup.PurgeExpiredTendersAsync(cancellationToken: cancellationToken);
        }

        var requests = await db.Set<VerificationRequest>()
            .AsNoTracking()
            .OrderByDescending(v => v.CreatedAt)
            .Take(200)
            .ToListAsync(cancellationToken);

        var orgIds = requests.Select(r => r.OrgId).Distinct().ToArray();
        var userIds = requests.Select(r => r.SubmittedByUserId).Distinct().ToArray();
        var reqIds = requests.Select(r => r.Id).ToArray();

        var orgs = await db.Organisations.AsNoTracking().Where(o => orgIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, cancellationToken);
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, cancellationToken);
        var decisions = await db.Set<VerificationDecisionHistory>()
            .AsNoTracking()
            .Where(d => reqIds.Contains(d.VerificationRequestId))
            .OrderByDescending(d => d.DecidedAt)
            .ToListAsync(cancellationToken);

        var payload = requests.Select(r => MapVerificationCaseDetail(
            r,
            orgs.GetValueOrDefault(r.OrgId),
            users.GetValueOrDefault(r.SubmittedByUserId),
            decisions.Where(d => d.VerificationRequestId == r.Id).ToList())).ToArray();

        return Results.Ok(payload);
    }

    private static async Task<IResult> GetVerificationSubmission(
        string submissionId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var cleanup = httpContext.RequestServices.GetService<ExpiredTenderCleanupService>();
        if (cleanup is not null)
        {
            await cleanup.PurgeExpiredTendersAsync(cancellationToken: cancellationToken);
        }

        var req = await db.Set<VerificationRequest>().AsNoTracking().SingleOrDefaultAsync(v => v.Id == submissionId, cancellationToken);
        if (req is null) return Results.NotFound();

        var org = await db.Organisations.AsNoTracking().SingleOrDefaultAsync(o => o.Id == req.OrgId, cancellationToken);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == req.SubmittedByUserId, cancellationToken);
        var decisions = await db.Set<VerificationDecisionHistory>()
            .AsNoTracking()
            .Where(d => d.VerificationRequestId == req.Id)
            .OrderByDescending(d => d.DecidedAt)
            .ToListAsync(cancellationToken);

        return Results.Ok(MapVerificationCaseDetail(req, org, user, decisions));
    }

    private static async Task<IResult> UpdateVerificationChecklist(
        string submissionId,
        AdminChecklistUpdateInput? input,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var cleanup = httpContext.RequestServices.GetService<ExpiredTenderCleanupService>();
        if (cleanup is not null)
        {
            await cleanup.PurgeExpiredTendersAsync(cancellationToken: cancellationToken);
        }

        if (input is null || string.IsNullOrWhiteSpace(input.Code))
        {
            return AdminGovernanceHttp.BadRequest("Checklist code and expectedRowVersion are required.");
        }

        var entity = await db.Set<VerificationRequest>().SingleOrDefaultAsync(v => v.Id == submissionId, cancellationToken);
        if (entity is null) return Results.NotFound();

        var meta = ReadMetaDictionary(entity.ChecklistState);
        var currentVersion = GetInt(meta, "rowVersion", 1);
        var expected = ResolveIfMatchOrBody(httpContext.Request.Headers.IfMatch.FirstOrDefault(), input.ExpectedRowVersion);
        if (expected != currentVersion)
        {
            return Results.Conflict(new { title = "Stale row version", status = StatusCodes.Status409Conflict, expected = currentVersion });
        }

        var checklist = ExtractChecklist(meta);
        var updatedChecklist = new List<Dictionary<string, object?>>();
        var found = false;
        foreach (var item in checklist)
        {
            var code = item.TryGetValue("code", out var cObj) ? cObj?.ToString() : null;
            if (string.Equals(code, input.Code, StringComparison.OrdinalIgnoreCase))
            {
                item["checked"] = input.Checked;
                item["notes"] = input.Notes?.Trim() ?? string.Empty;
                found = true;
            }
            updatedChecklist.Add(item);
        }

        if (!found)
        {
            updatedChecklist.Add(new Dictionary<string, object?>
            {
                ["code"] = input.Code.Trim(),
                ["label"] = input.Code.Trim(),
                ["description"] = string.Empty,
                ["checked"] = input.Checked,
                ["notes"] = input.Notes?.Trim() ?? string.Empty
            });
        }

        var canonicalAdminId = httpContext.User.FindFirst("sub")?.Value;
        if (!string.IsNullOrWhiteSpace(canonicalAdminId)
            && await db.Users.AsNoTracking().AnyAsync(u => u.Id == canonicalAdminId, cancellationToken))
        {
            entity.AssignedAdminUserId = canonicalAdminId;
        }

        meta["checklist"] = updatedChecklist;
        meta["rowVersion"] = currentVersion + 1;
        entity.ChecklistState = JsonSerializer.Serialize(meta, Json);

        var org = await db.Organisations.AsNoTracking().SingleOrDefaultAsync(o => o.Id == entity.OrgId, cancellationToken);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == entity.SubmittedByUserId, cancellationToken);
        var decisions = await db.Set<VerificationDecisionHistory>()
            .AsNoTracking()
            .Where(d => d.VerificationRequestId == entity.Id)
            .OrderByDescending(d => d.DecidedAt)
            .ToListAsync(cancellationToken);

        db.Set<AuditLogEvent>().Add(new AuditLogEvent
        {
            Id = "aud_" + Guid.NewGuid().ToString("N"),
            EntityType = "VerificationRequest",
            EntityId = entity.Id,
            ActionType = "VerificationChecklistUpdated",
            ActorUserId = entity.AssignedAdminUserId,
            ActorRole = "PlatformAdmin",
            ActorOrgId = entity.OrgId,
            Summary = $"Updated verification checklist item {input.Code} = {input.Checked}.",
            OccurredAt = DateTimeOffset.UtcNow,
            RequestId = httpContext.TraceIdentifier
        });

        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(MapVerificationCaseDetail(entity, org, user, decisions));
    }

    private static async Task<IResult> DecideVerificationSubmission(
        string submissionId,
        AdminVerificationDecisionInput? input,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var cleanup = httpContext.RequestServices.GetService<ExpiredTenderCleanupService>();
        if (cleanup is not null)
        {
            await cleanup.PurgeExpiredTendersAsync(cancellationToken: cancellationToken);
        }

        if (input is null || string.IsNullOrWhiteSpace(input.Decision) || string.IsNullOrWhiteSpace(input.Reason))
        {
            return AdminGovernanceHttp.BadRequest("decision, reason, and expectedRowVersion are required.");
        }

        var normalizedState = NormalizeDecisionState(input.Decision);
        if (normalizedState is null)
        {
            return AdminGovernanceHttp.BadRequest("Unsupported verification decision.");
        }

        var entity = await db.Set<VerificationRequest>().SingleOrDefaultAsync(v => v.Id == submissionId, cancellationToken);
        if (entity is null) return Results.NotFound();

        var org = await db.Organisations.SingleOrDefaultAsync(o => o.Id == entity.OrgId, cancellationToken);
        if (org is null) return Results.NotFound();

        var meta = ReadMetaDictionary(entity.ChecklistState);
        var currentVersion = GetInt(meta, "rowVersion", 1);
        var expected = ResolveIfMatchOrBody(httpContext.Request.Headers.IfMatch.FirstOrDefault(), input.ExpectedRowVersion);
        if (expected != currentVersion)
        {
            return Results.Conflict(new { title = "Stale row version", status = StatusCodes.Status409Conflict, expected = currentVersion });
        }

        var now = DateTimeOffset.UtcNow;
        var priorState = org.VerificationState;
        entity.Status = normalizedState;
        entity.ReviewedAt = now;
        entity.RejectionRationale = normalizedState is "Rejected" or "NeedsInformation" or "Revoked" ? input.Reason.Trim() : null;
        meta["rowVersion"] = currentVersion + 1;
        entity.ChecklistState = JsonSerializer.Serialize(meta, Json);

        org.VerificationState = normalizedState;
        if (normalizedState == "Verified")
        {
            org.VerifiedScopeLabel = string.IsNullOrWhiteSpace(input.VerifiedScope)
                ? "Business Registration & CIDA Grade Documented (Not Workmanship Guarantee)"
                : input.VerifiedScope.Trim();
            DateOnly parsedExp;
            if (!string.IsNullOrWhiteSpace(input.ExpiresAtUtc)
                && (DateTimeOffset.TryParse(input.ExpiresAtUtc.Trim(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var expDto)
                    || DateOnly.TryParse(input.ExpiresAtUtc.Trim(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _)))
            {
                org.VerificationExpiresAt = DateTimeOffset.TryParse(input.ExpiresAtUtc.Trim(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out expDto)
                    ? DateOnly.FromDateTime(expDto.UtcDateTime)
                    : DateOnly.TryParse(input.ExpiresAtUtc.Trim(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out parsedExp)
                        ? parsedExp
                        : DateOnly.FromDateTime(now.AddYears(1).UtcDateTime);
            }
            else
            {
                org.VerificationExpiresAt = DateOnly.FromDateTime(now.AddYears(1).UtcDateTime);
            }

            // Promote registering owner/applicant membership from onboarding placeholder to active ContractorPM
            // so M2 Tender/Quotation/Agreement & AI Vault gates recognise the newly verified firm's PM.
            var ownerMemberships = await db.Set<OrganisationMembership>()
                .Where(m => m.OrgId == org.Id
                    && (m.UserId == org.OwnerPmUserId || m.UserId == entity.SubmittedByUserId)
                    && m.RevokedAt == null)
                .ToListAsync(cancellationToken);

            if (ownerMemberships.Count == 0 && !string.IsNullOrWhiteSpace(org.OwnerPmUserId))
            {
                db.Set<OrganisationMembership>().Add(new OrganisationMembership
                {
                    Id = "mem_" + Guid.NewGuid().ToString("N")[..16],
                    OrgId = org.Id,
                    UserId = org.OwnerPmUserId,
                    MembershipRole = AccountCategories.ContractorPm,
                    Status = "Active",
                    JoinedAt = now,
                    CreatedAt = now
                });
            }
            else
            {
                foreach (var membership in ownerMemberships)
                {
                    membership.MembershipRole = AccountCategories.ContractorPm;
                    membership.Status = "Active";
                }
            }
        }
        else
        {
            org.FeaturedOnLanding = false;
        }

        // Resolve canonical User FK for VerificationDecisionHistory.ActorAdminUserId (never fall back to applicant contractor ID)
        var adminId = httpContext.User.FindFirst("sub")?.Value;
        if (string.IsNullOrWhiteSpace(adminId))
        {
            adminId = await db.Users.AsNoTracking()
                .Where(u => u.AccountCategory == AccountCategories.PlatformAdmin && u.AccountState == AccountStates.Active)
                .Select(u => u.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(adminId))
            {
                return Results.Problem(
                    title: "unauthenticated",
                    detail: "Authenticated Platform Admin identity is required.",
                    statusCode: StatusCodes.Status401Unauthorized);
            }
        }

        db.Set<VerificationDecisionHistory>().Add(new VerificationDecisionHistory
        {
            Id = "vdh_" + Guid.NewGuid().ToString("N")[..16],
            VerificationRequestId = entity.Id,
            OrgId = org.Id,
            ActorAdminUserId = adminId,
            PriorState = priorState,
            ResultState = normalizedState,
            Reason = input.Reason.Trim(),
            DecidedAt = now
        });

        db.Set<AuditLogEvent>().Add(new AuditLogEvent
        {
            Id = "aud_" + Guid.NewGuid().ToString("N"),
            EntityType = "Organisation",
            EntityId = org.Id,
            ActionType = $"Verification{normalizedState}",
            ActorUserId = httpContext.User.FindFirst("sub")?.Value,
            ActorRole = "PlatformAdmin",
            ActorOrgId = org.Id,
            Summary = $"Admin recorded verification decision '{normalizedState}' for organisation '{org.LegalName}'.",
            Rationale = input.Reason.Trim(),
            OccurredAt = now,
            RequestId = httpContext.TraceIdentifier
        });

        await db.SaveChangesAsync(cancellationToken);

        var applicant = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == entity.SubmittedByUserId, cancellationToken);
        var decisions = await db.Set<VerificationDecisionHistory>()
            .AsNoTracking()
            .Where(d => d.VerificationRequestId == entity.Id)
            .OrderByDescending(d => d.DecidedAt)
            .ToListAsync(cancellationToken);

        return Results.Ok(MapVerificationCaseDetail(entity, org, applicant, decisions));
    }

    private static async Task<IResult> PreviewVerificationEvidence(
        string submissionId,
        string fileId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        BuildZync.Application.Abstractions.IObjectStorageService storage,
        CancellationToken cancellationToken)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var cleanup = httpContext.RequestServices.GetService<ExpiredTenderCleanupService>();
        if (cleanup is not null)
        {
            await cleanup.PurgeExpiredTendersAsync(cancellationToken: cancellationToken);
        }

        var entity = await db.Set<VerificationRequest>().AsNoTracking().SingleOrDefaultAsync(v => v.Id == submissionId, cancellationToken);
        if (entity is null) return Results.NotFound();

        var meta = ReadMetaDictionary(entity.ChecklistState);
        var evidenceVersion = GetInt(meta, "evidenceVersion", 1);
        string? linkedAssetId = null;
        string? resolvedFileName = null;
        if (meta.TryGetValue("files", out var filesObj) && filesObj is JsonElement flEl && flEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in flEl.EnumerateArray())
            {
                var fid = f.TryGetProperty("fileId", out var fIdEl) ? fIdEl.GetString() : null;
                if (string.Equals(fid, fileId, StringComparison.OrdinalIgnoreCase))
                {
                    if (f.TryGetProperty("fileAssetId", out var faEl)) linkedAssetId = faEl.GetString();
                    if (f.TryGetProperty("fileName", out var fnEl)) resolvedFileName = fnEl.GetString();
                    break;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(linkedAssetId) && (fileId.StartsWith("ast_", StringComparison.OrdinalIgnoreCase)))
        {
            linkedAssetId = fileId;
        }

        var fileName = resolvedFileName ?? (fileId switch
        {
            "verf_cida" => entity.CidaCertificateFileUrl,
            "verf_brn" => entity.BrnDocumentUrl,
            "verf_tax" => entity.TaxClearanceUrl ?? "tax-clearance.pdf",
            _ => fileId
        });

        string? presignedUrl = null;
        string? mimeType = null;
        long? sizeBytes = null;
        if (!string.IsNullOrWhiteSpace(linkedAssetId))
        {
            var asset = await db.Set<FileAsset>().AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == linkedAssetId && a.OrgId == entity.OrgId && (a.StorageState == "Active" || a.StorageState == "Stored"), cancellationToken);
            if (asset is not null)
            {
                mimeType = asset.MimeType;
                sizeBytes = asset.SizeBytes;
                var storedBytes = await storage.TryReadBytesAsync(asset.ObjectKey, cancellationToken);
                if (storedBytes is { Length: > 0 } || storage.IsRemotePresign)
                {
                    var grant = await storage.CreatePresignedDownloadAsync(
                        new BuildZync.Application.Abstractions.PresignedDownloadRequest(
                            asset.Id,
                            asset.ObjectKey,
                            fileName,
                            asset.MimeType,
                            Inline: true,
                            TimeSpan.FromSeconds(Math.Clamp(storage.Options.PresignDownloadExpirySeconds, 60, 1800))),
                        cancellationToken);
                    presignedUrl = grant.DownloadUrl;
                }
            }
        }

        var summaryText = !string.IsNullOrWhiteSpace(presignedUrl)
            ? "Verified private evidence stored in object storage; short-lived presigned preview grant issued."
            : "Verification metadata record from PostgreSQL; document bytes reside in private evidence storage.";

        return Results.Ok(new
        {
            fileId,
            fileAssetId = linkedAssetId,
            docType = "Verification Evidence",
            fileName,
            fileFormat = string.Equals(mimeType, "application/pdf", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(mimeType) ? "PDF" : mimeType,
            mimeType = mimeType ?? "application/pdf",
            sizeLabel = sizeBytes.HasValue
                ? (sizeBytes.Value >= 1024 * 1024 ? $"{sizeBytes.Value / (1024.0 * 1024.0):0.0} MB" : $"{Math.Max(1, sizeBytes.Value / 1024)} KB")
                : "1.0 MB",
            uploadedAtUtc = entity.CreatedAt.ToString("O"),
            status = "Available",
            downloadUrl = presignedUrl,
            previewUrl = presignedUrl,
            storageProvider = storage.ProviderName,
            previewSummary = summaryText,
            version = evidenceVersion,
            summaryText,
            disclaimer = !string.IsNullOrWhiteSpace(presignedUrl)
                ? "Short-lived R2 storage preview grant for Platform Admin review — no raw bucket ObjectKey exposed."
                : "Metadata-only preview — original verification artifacts stay isolated in private contractor evidence storage.",
            grantExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(10).ToString("O")
        });
    }

    private static async Task<IResult> ListAuditLogs(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        if (httpContext.User?.Identity?.IsAuthenticated != true
            && services.GetService<IAdminGovernanceWorkspace>() is not null)
        {
            Guid? subjectId = Guid.TryParse(httpContext.Request.Query["subjectId"].FirstOrDefault(), out var parsedSubject)
                ? parsedSubject
                : null;
            var syntheticCategory = httpContext.Request.Query["category"].FirstOrDefault();
            var policy = services.GetRequiredService<AdminAnnouncementProjectionPolicy>();
            return await AdminGovernanceOperationalEndpoints.ListAudit(
                subjectId, syntheticCategory, httpContext, actorFactory, policy, services, cancellationToken);
        }

        var (actor, error) = await AdminGovernanceHttp.ResolveAdminActorAsync(httpContext, actorFactory, cancellationToken);
        if (error is not null || actor is null) return error!;

        var page = Math.Max(1, int.TryParse(httpContext.Request.Query["page"], out var p) ? p : 1);
        var pageSize = Math.Clamp(int.TryParse(httpContext.Request.Query["pageSize"], out var ps) ? ps : 25, 1, 100);
        var search = httpContext.Request.Query["search"].FirstOrDefault()?.Trim();
        var entityFilter = httpContext.Request.Query["entity"].FirstOrDefault()?.Trim();
        var categoryFilter = httpContext.Request.Query["category"].FirstOrDefault()?.Trim();
        var outcomeFilter = httpContext.Request.Query["outcome"].FirstOrDefault()?.Trim();
        var dateFromRaw = httpContext.Request.Query["from"].FirstOrDefault() ?? httpContext.Request.Query["dateFrom"].FirstOrDefault();
        var dateToRaw = httpContext.Request.Query["to"].FirstOrDefault() ?? httpContext.Request.Query["dateTo"].FirstOrDefault();

        var query = db.Set<AuditLogEvent>().AsNoTracking();
        if (DateTimeOffset.TryParse(dateFromRaw, out var fromUtc))
        {
            query = query.Where(e => e.OccurredAt >= fromUtc);
        }
        if (DateTimeOffset.TryParse(dateToRaw, out var toUtc))
        {
            var endOfDay = toUtc.Hour == 0 && toUtc.Minute == 0 && toUtc.Second == 0
                ? toUtc.AddDays(1)
                : toUtc;
            query = query.Where(e => e.OccurredAt <= endOfDay);
        }
        if (!string.IsNullOrWhiteSpace(entityFilter) && !string.Equals(entityFilter, "all", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(e => e.EntityType == entityFilter);
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var searchLower = search.ToLowerInvariant();
            query = query.Where(e =>
                e.Summary.ToLower().Contains(searchLower)
                || e.EntityId.ToLower().Contains(searchLower)
                || e.ActionType.ToLower().Contains(searchLower)
                || e.EntityType.ToLower().Contains(searchLower)
                || e.ActorRole.ToLower().Contains(searchLower));
        }

        var candidates = await query
            .OrderByDescending(e => e.OccurredAt)
            .Take(2000)
            .ToListAsync(cancellationToken);

        var projected = candidates.Select(e => (Row: e, Category: MapAuditCategory(e), Outcome: MapAuditOutcome(e)));

        if (!string.IsNullOrWhiteSpace(categoryFilter) && !string.Equals(categoryFilter, "all", StringComparison.OrdinalIgnoreCase))
        {
            if (categoryFilter.Equals("activity", StringComparison.OrdinalIgnoreCase))
            {
                projected = projected.Where(x => x.Category is not ("signin" or "access"));
            }
            else if (categoryFilter is "signin" or "verification" or "access")
            {
                projected = projected.Where(x => string.Equals(x.Category, categoryFilter, StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                projected = projected.Where(x =>
                    x.Row.ActionType.Contains(categoryFilter, StringComparison.OrdinalIgnoreCase)
                    || x.Row.EntityType.Contains(categoryFilter, StringComparison.OrdinalIgnoreCase));
            }
        }

        if (!string.IsNullOrWhiteSpace(outcomeFilter) && !string.Equals(outcomeFilter, "all", StringComparison.OrdinalIgnoreCase))
        {
            projected = projected.Where(x => string.Equals(x.Outcome, outcomeFilter, StringComparison.OrdinalIgnoreCase));
        }

        var filtered = projected.ToList();
        var totalCount = filtered.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize));
        var safePage = Math.Clamp(page, 1, totalPages);
        var pageRows = filtered
            .Skip((safePage - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        var actorUserIds = pageRows
            .Select(x => x.Row.ActorUserId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct()
            .ToArray();
        var actorNameLookup = actorUserIds.Length == 0
            ? new Dictionary<string, string>()
            : await db.Users.AsNoTracking()
                .Where(u => actorUserIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);

        var items = pageRows
            .Select(x => MapAuditEvent(x.Row, actorNameLookup))
            .ToArray();

        return Results.Ok(new
        {
            items,
            totalCount,
            page = safePage,
            pageSize,
            totalPages,
            hasPrevious = safePage > 1,
            hasNext = safePage < totalPages
        });
    }

    private static async Task<IResult> GetAuditLogById(
        string auditEventId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        if (httpContext.User?.Identity?.IsAuthenticated != true
            && services.GetService<IAdminGovernanceWorkspace>() is not null
            && Guid.TryParse(auditEventId, out var syntheticEventId))
        {
            var policy = services.GetRequiredService<AdminAnnouncementProjectionPolicy>();
            return await AdminGovernanceOperationalEndpoints.GetAuditEvent(
                syntheticEventId, httpContext, actorFactory, policy, services, cancellationToken);
        }

        var (actor, error) = await AdminGovernanceHttp.ResolveAdminActorAsync(httpContext, actorFactory, cancellationToken);
        if (error is not null || actor is null) return error!;

        var row = await db.Set<AuditLogEvent>().AsNoTracking().SingleOrDefaultAsync(e => e.Id == auditEventId, cancellationToken);
        if (row is null) return Results.NotFound();

        string? resolvedActorName = null;
        if (!string.IsNullOrWhiteSpace(row.ActorUserId))
        {
            resolvedActorName = await db.Users.AsNoTracking()
                .Where(u => u.Id == row.ActorUserId)
                .Select(u => u.FullName)
                .FirstOrDefaultAsync(cancellationToken);
        }

        return Results.Ok(new
        {
            id = row.Id,
            category = MapAuditCategory(row),
            actionType = row.ActionType,
            actorName = resolvedActorName ?? row.ActorRole,
            actorRole = row.ActorRole,
            targetEntity = row.EntityType,
            targetRecordId = row.EntityId,
            outcome = MapAuditOutcome(row),
            correlationId = row.RequestId ?? row.Id,
            summary = row.Summary,
            timestampUtc = row.OccurredAt.ToString("O"),
            sourceIpMasked = MaskIpAddress(row.IpAddress),
            reason = row.Rationale,
            metadata = new Dictionary<string, object?> { ["projectId"] = row.ProjectId, ["actorOrgId"] = row.ActorOrgId, ["entityType"] = row.EntityType }
        });
    }

    private static object MapAuditEvent(AuditLogEvent e, IReadOnlyDictionary<string, string>? actorNames = null) => new
    {
        id = e.Id,
        category = MapAuditCategory(e),
        actionType = e.ActionType,
        actorName = !string.IsNullOrWhiteSpace(e.ActorUserId) && actorNames is not null && actorNames.TryGetValue(e.ActorUserId, out var fullName)
            ? fullName
            : e.ActorRole,
        actorRole = e.ActorRole,
        targetEntity = e.EntityType,
        targetRecordId = e.EntityId,
        outcome = MapAuditOutcome(e),
        correlationId = e.RequestId ?? e.Id,
        summary = e.Summary,
        timestampUtc = e.OccurredAt.ToString("O"),
        sourceIpMasked = MaskIpAddress(e.IpAddress)
    };

    private static string MaskIpAddress(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return "127.0.0.*";
        var trimmed = ip.Trim();
        var lastDot = trimmed.LastIndexOf('.');
        if (lastDot > 0)
        {
            return trimmed[..(lastDot + 1)] + "*";
        }
        var lastColon = trimmed.LastIndexOf(':');
        if (lastColon > 0)
        {
            return trimmed[..(lastColon + 1)] + "*";
        }
        return "***";
    }

    private static string MapAuditCategory(AuditLogEvent e)
    {
        if (e.EntityType.Contains("Verification", StringComparison.OrdinalIgnoreCase)
            || e.ActionType.Contains("Verification", StringComparison.OrdinalIgnoreCase))
        {
            return "verification";
        }
        if (e.EntityType.Contains("Session", StringComparison.OrdinalIgnoreCase)
            || e.ActionType.Contains("SignIn", StringComparison.OrdinalIgnoreCase)
            || e.ActionType.Contains("Mfa", StringComparison.OrdinalIgnoreCase)
            || e.ActionType.Contains("Auth", StringComparison.OrdinalIgnoreCase))
        {
            return "signin";
        }
        if (e.ActionType.Contains("Denied", StringComparison.OrdinalIgnoreCase)
            || e.ActionType.Contains("Access", StringComparison.OrdinalIgnoreCase)
            || e.ActionType.Contains("Suspend", StringComparison.OrdinalIgnoreCase)
            || e.ActionType.Contains("Restrict", StringComparison.OrdinalIgnoreCase))
        {
            return "access";
        }
        return "activity";
    }

    private static string MapAuditOutcome(AuditLogEvent e)
    {
        if (e.ActionType.Contains("Denied", StringComparison.OrdinalIgnoreCase)
            || e.ActionType.Contains("Forbidden", StringComparison.OrdinalIgnoreCase))
        {
            return "Denied";
        }
        if (e.ActionType.Contains("Failed", StringComparison.OrdinalIgnoreCase)
            || e.ActionType.Contains("Error", StringComparison.OrdinalIgnoreCase))
        {
            return "Failed";
        }
        return "Success";
    }

    private static object MapVerificationCaseDetail(
        VerificationRequest v,
        Organisation? org,
        User? applicant,
        List<VerificationDecisionHistory> decisions)
    {
        var meta = ReadMetaDictionary(v.ChecklistState);
        var rowVersion = GetInt(meta, "rowVersion", 1);
        var evidenceVersion = GetInt(meta, "evidenceVersion", 1);
        var checklist = ExtractChecklist(meta);
        var files = new List<object>();

        if (meta.TryGetValue("files", out var filesObj) && filesObj is JsonElement flEl && flEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in flEl.EnumerateArray())
            {
                files.Add(new
                {
                    fileId = f.TryGetProperty("fileId", out var fid) ? fid.GetString() ?? "verf_1" : "verf_1",
                    fileAssetId = f.TryGetProperty("fileAssetId", out var faId) ? faId.GetString() : null,
                    docType = f.TryGetProperty("docType", out var dt) ? dt.GetString() ?? "Document" : "Document",
                    fileName = f.TryGetProperty("fileName", out var fn) ? fn.GetString() ?? "evidence.pdf" : "evidence.pdf",
                    fileFormat = "PDF",
                    sizeLabel = f.TryGetProperty("sizeLabel", out var sl) ? sl.GetString() ?? "1.0 MB" : "1.0 MB",
                    uploadedAtUtc = v.CreatedAt.ToString("O"),
                    status = "Available"
                });
            }
        }
        else
        {
            files.Add(new { fileId = "verf_cida", docType = "CIDA Certificate", fileName = v.CidaCertificateFileUrl, fileFormat = "PDF", sizeLabel = "1.0 MB", uploadedAtUtc = v.CreatedAt.ToString("O"), status = "Available" });
            files.Add(new { fileId = "verf_brn", docType = "Business Registration", fileName = v.BrnDocumentUrl, fileFormat = "PDF", sizeLabel = "1.0 MB", uploadedAtUtc = v.CreatedAt.ToString("O"), status = "Available" });
        }

        return new
        {
            id = v.Id,
            orgId = v.OrgId,
            companyName = org?.TradingName ?? org?.LegalName ?? v.OrgId,
            legalName = org?.LegalName ?? v.OrgId,
            applicantName = applicant?.FullName ?? "Contractor PM",
            district = org?.LocationSummary ?? "Colombo",
            yearsInBusiness = org?.ExperienceYears ?? 0,
            businessRegNo = org?.BusinessRegNo ?? string.Empty,
            cidaGrade = org?.CidaGrade ?? string.Empty,
            accountState = applicant?.AccountState ?? "Active",
            verificationState = FormatDisplayState(org?.VerificationState ?? v.Status),
            featuredOnLanding = org?.FeaturedOnLanding ?? false,
            currentEvidenceVersion = evidenceVersion,
            rowVersion,
            submittedAtUtc = v.CreatedAt.ToString("O"),
            verifiedScope = org?.VerifiedScopeLabel,
            certificateExpiresAtUtc = org?.VerificationExpiresAt?.ToString("yyyy-MM-dd"),
            evidenceHistory = new[]
            {
                new
                {
                    version = evidenceVersion,
                    uploadedAtUtc = v.CreatedAt.ToString("O"),
                    submittedByName = applicant?.FullName ?? "Contractor PM",
                    files
                }
            },
            checklist,
            decisionHistory = decisions.Select(d => new
            {
                id = d.Id,
                evidenceVersion,
                decision = FormatDisplayState(d.ResultState),
                verifiedScope = org?.VerifiedScopeLabel ?? string.Empty,
                expiresAtUtc = org?.VerificationExpiresAt?.ToString("yyyy-MM-dd"),
                reason = d.Reason ?? string.Empty,
                adminName = "Platform Admin",
                timestampUtc = d.DecidedAt.ToString("O")
            }).ToArray()
        };
    }

    private static string FormatDisplayState(string raw) => raw switch
    {
        "PendingReview" => "Pending Review",
        "NeedsInformation" => "Needs Information",
        _ => raw
    };

    private static string? NormalizeDecisionState(string raw) => raw.Trim() switch
    {
        "Verified" or "Approve" => "Verified",
        "Needs Information" or "NeedsInformation" => "NeedsInformation",
        "Rejected" => "Rejected",
        "Revoked" => "Revoked",
        _ => null
    };

    private static int ResolveIfMatchOrBody(string? headerVal, int bodyExpected)
    {
        if (!string.IsNullOrWhiteSpace(headerVal))
        {
            var trimmed = headerVal.Trim().Trim('"');
            if (int.TryParse(trimmed, out var parsed)) return parsed;
        }
        return bodyExpected;
    }

    private static Dictionary<string, object?> ReadMetaDictionary(string? json)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(json)) return [];
            return JsonSerializer.Deserialize<Dictionary<string, object?>>(json, Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static int GetInt(Dictionary<string, object?> map, string key, int fallback)
    {
        if (!map.TryGetValue(key, out var val) || val is null) return fallback;
        if (val is int i) return i;
        if (val is JsonElement je && je.TryGetInt32(out var j)) return j;
        return fallback;
    }

    private static List<Dictionary<string, object?>> ExtractChecklist(Dictionary<string, object?> meta)
    {
        var list = new List<Dictionary<string, object?>>();
        if (meta.TryGetValue("checklist", out var cl) && cl is JsonElement je && je.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in je.EnumerateArray())
            {
                var d = JsonSerializer.Deserialize<Dictionary<string, object?>>(item.GetRawText(), Json);
                if (d is not null) list.Add(d);
            }
        }
        if (list.Count > 0) return list;

        return
        [
            new() { ["code"] = "CHK-BRN", ["label"] = "Business Registration Valid", ["description"] = "Verify Registrar of Companies BR document.", ["checked"] = false, ["notes"] = "" },
            new() { ["code"] = "CHK-CIDA", ["label"] = "CIDA Registration Grade Confirmed", ["description"] = "Verify CIDA grade and certificate expiry.", ["checked"] = false, ["notes"] = "" },
            new() { ["code"] = "CHK-TAX", ["label"] = "Tax Compliance Verified", ["description"] = "Verify TIN / tax clearance status.", ["checked"] = false, ["notes"] = "" },
            new() { ["code"] = "CHK-ID", ["label"] = "PM Identity & Authorisation", ["description"] = "Confirm signatory identity and company authority.", ["checked"] = false, ["notes"] = "" }
        ];
    }
}
