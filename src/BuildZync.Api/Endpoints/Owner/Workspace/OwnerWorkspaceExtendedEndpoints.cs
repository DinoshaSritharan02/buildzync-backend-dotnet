using System.Text;
using System.Text.Json;
using BuildZync.Api.Endpoints.Tender;
using BuildZync.Application.Identity;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Procurement;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using CommercialPaymentRecord = BuildZync.Domain.Modules.Commercial.ExternalPaymentRecord;
using CommercialMilestoneClaim = BuildZync.Domain.Modules.Commercial.MilestoneClaim;

namespace BuildZync.Api.Endpoints.Owner.Workspace;

public sealed record OwnerClaimRejectInput(string? Reason = null, string? RejectionReason = null, string? ClarificationText = null);

public sealed record OwnerScopeChangeInput(
    string Title,
    string? WorkItem = null,
    string? Description = null,
    string? Reason = null,
    int? DesiredScheduleShiftDays = null);

public sealed record OwnerVariationClarifyInput(string? ClarificationNote = null, string? Note = null);

public sealed record OwnerDecisionRejectInput(string? Reason = null, string? RejectionReason = null);

public sealed record OwnerStandardMaterialDecisionInput(
    bool Approved = true,
    string? Notes = null,
    string? Reason = null);

public sealed record OwnerMaterialAdvanceRemittanceInput(
    string ReferenceNumber,
    string? ReceiptName = null,
    long? AmountMinorUnits = null,
    string? SlipFileAssetId = null,
    string? SlipImageUrl = null,
    string? PaymentMethod = null,
    string? BankName = null);

public sealed record OwnerDocumentCommentInput(
    string? Comment = null,
    string? CommentText = null,
    string? DocumentRevisionId = null,
    int? PageNumber = null);

public sealed record OwnerChatTranslateInput(
    string? MessageId = null,
    string? Text = null,
    string TargetLocale = "en");

public sealed record OwnerChatFormalizeInput(
    string DraftText,
    string TargetLocale = "en");

public sealed record OwnerHandoverReturnInput(
    string? Reason = null,
    string? ReturnReason = null);

public sealed record OwnerContractorReviewInput(
    double? OverallRating = null,
    int? RatingOverall = null,
    int? PunctualityRating = null,
    int? RatingPunctuality = null,
    int? QualityRating = null,
    int? RatingQuality = null,
    int? BudgetRating = null,
    int? RatingBudget = null,
    string? ReviewTitle = null,
    string? Comment = null,
    string? ReviewText = null,
    bool? IsPublic = true);

/// <summary>
/// PostgreSQL-backed Project Owner Active Workspace extended endpoints closing all Flutter
/// parity gaps across notifications, task rectification &amp; published evidence, document
/// revisions &amp; comments, claim rejection, Owner scope-change requests, material decisions,
/// trilingual advisory translation/formalization, handover dossier, and verified reviews.
/// </summary>
public static class OwnerWorkspaceExtendedEndpoints
{
    public static IEndpointRouteBuilder MapOwnerWorkspaceExtendedEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var owner = app.MapGroup("")
            .WithTags("Owner - Workspace");

        // Task rectification & published evidence
        owner.MapGet("/v1/owner/projects/{projectId}/tasks/{taskId}/rectification-history", GetTaskRectificationHistory);
        owner.MapGet("/v1/owner/projects/{projectId}/tasks/{taskId}/evidence-revisions", GetTaskEvidenceRevisions);

        // Notifications & deep links
        owner.MapGet("/v1/owner/projects/{projectId}/notifications/revisions", ListRevisionNotifications);
        owner.MapPost("/v1/owner/projects/{projectId}/notifications/revisions/{notificationId}/read", MarkProjectNotificationRead);
        owner.MapGet("/v1/owner/projects/{projectId}/notifications", ListProjectNotifications);
        owner.MapPost("/v1/owner/projects/{projectId}/notifications/{notificationId}/read", MarkProjectNotificationRead);
        owner.MapPost("/v1/owner/projects/{projectId}/notifications/read-all", MarkAllProjectNotificationsRead);
        owner.MapGet("/v1/owner/projects/{projectId}/notifications/resolve-deep-link", ResolveProjectDeepLink);

        owner.MapGet("/v1/owner/notifications", ListAllOwnerNotifications);
        owner.MapPost("/v1/owner/notifications/{notificationId}/read", MarkOwnerNotificationRead);
        owner.MapPost("/v1/owner/notifications/read-all", MarkAllOwnerNotificationsRead);
        owner.MapGet("/v1/owner/notifications/resolve-deep-link", ResolveOwnerDeepLink);

        // Documents (revisions, comments, acknowledgement, download metadata)
        owner.MapGet("/v1/owner/projects/{projectId}/documents/{documentId}/revision-history", ListDocumentRevisions);
        owner.MapGet("/v1/owner/projects/{projectId}/documents/{documentId}/comments", ListDocumentComments);
        owner.MapPost("/v1/owner/projects/{projectId}/documents/{documentId}/comments", AddDocumentComment);
        owner.MapPost("/v1/owner/projects/{projectId}/documents/{documentId}/revisions/{revisionId}/acknowledge", AcknowledgeDocumentRevision);
        owner.MapGet("/v1/owner/projects/{projectId}/documents/{documentId}/revisions/{revisionId}/download", DownloadDocumentRevision);

        // Claims & Variations & Material Decisions
        owner.MapPost("/v1/owner/projects/{projectId}/claims/{claimId}/reject", RejectOwnerClaim);
        owner.MapPost("/v1/owner/projects/{projectId}/variations/scope-change", CreateOwnerScopeChangeRequest);
        owner.MapPost("/v1/owner/projects/{projectId}/variations/{variationId}/clarify", RequestVariationClarification);
        owner.MapPost("/v1/owner/projects/{projectId}/variations/{variationId}/withdraw", WithdrawOwnerVariation);

        owner.MapPost("/v1/owner/projects/{projectId}/decisions/{decisionId}/reject", RejectDecisionOptions);
        owner.MapPost("/v1/owner/projects/{projectId}/decisions/{decisionId}/material-decision", DecideStandardMaterial);
        owner.MapPost("/v1/owner/projects/{projectId}/decisions/{decisionId}/advance-remittance", RecordMaterialAdvanceRemittance);

        // Advisory Trilingual Chat Helpers mapped in TrilingualAiEndpoints.cs
        // owner.MapPost("/v1/owner/projects/{projectId}/chat/translate", TranslateChatMessage);
        // owner.MapPost("/v1/owner/projects/{projectId}/chat/formalize", FormalizeChatDraft);

        // Handover Dossier, Lifecycle History, Rectification Return & Contractor Review
        owner.MapGet("/v1/owner/projects/{projectId}/handover", GetDigitalHandoverPackage);
        owner.MapGet("/v1/owner/projects/{projectId}/handover/events", ListHandoverEvents);
        owner.MapPost("/v1/owner/projects/{projectId}/handover/return-rectification", ReturnHandoverForRectification);
        owner.MapGet("/v1/owner/projects/{projectId}/reviews", ListOwnerReviews);
        owner.MapPost("/v1/owner/projects/{projectId}/reviews", SubmitContractorReview);

        return app;
    }

    private static async Task<(ActorContext? Actor, Project? Project, IResult? Error)> ResolveOwnedProjectAsync(
        string projectId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var resolved = await TenderSessionActor.ResolveAsync(http, ct);
        if (!resolved.Authenticated || resolved.Actor is null)
            return (null, null, Results.Unauthorized());

        if (resolved.Actor.Role != ActorRole.Owner)
            return (null, null, Results.Forbid());

        var candidateIds = new List<string> { projectId };
        if (Guid.TryParse(projectId, out var parsedGuid))
        {
            candidateIds.Add($"prj_{parsedGuid:N}");
            candidateIds.Add(parsedGuid.ToString("D"));
        }

        var project = await db.Projects
            .FirstOrDefaultAsync(p => candidateIds.Contains(p.Id) && p.OwnerUserId == resolved.Actor.UserId, ct);

        return project is null
            ? (null, null, Results.NotFound())
            : (resolved.Actor, project, null);
    }

    private static async Task<IResult> GetTaskRectificationHistory(
        string projectId,
        string taskId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || actor is null || project is null) return error!;

        var task = await db.Set<ProjectTask>()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == taskId && t.ProjectId == project.Id, ct);
        if (task is null) return Results.NotFound();

        var events = await db.Set<TaskDefectEvent>()
            .AsNoTracking()
            .Where(e => e.ProjectId == project.Id && e.TaskId == task.Id)
            .OrderBy(e => e.CreatedAt)
            .ToListAsync(ct);

        var items = events.Select(e => new
        {
            id = e.Id,
            taskId = e.TaskId,
            eventType = MapRectificationEventType(e.EventType),
            timestamp = e.CreatedAt,
            version = e.RoundNo,
            actorRole = e.EventType.Contains("Owner", StringComparison.OrdinalIgnoreCase) || e.EventType.Contains("Issue", StringComparison.OrdinalIgnoreCase) || e.EventType == "Accepted"
                ? "Project Owner"
                : "Contractor PM",
            note = e.IssueNote,
            photoUrls = e.EvidenceFileId is not null ? new[] { $"/v1/owner/projects/{project.Id}/evidence/{e.EvidenceFileId}" } : Array.Empty<string>(),
            status = MapDefectStatus(e.EventType),
            isOwnerAction = e.ActorUserId == actor.UserId,
            safeSummary = e.IssueNote ?? $"{e.EventType} (round {e.RoundNo})"
        }).ToList();

        return Results.Ok(new { taskId = task.Id, items });
    }

    private static async Task<IResult> GetTaskEvidenceRevisions(
        string projectId,
        string taskId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (_, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || project is null) return error!;

        var task = await db.Set<ProjectTask>()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == taskId && t.ProjectId == project.Id, ct);
        if (task is null) return Results.NotFound();

        // Owner never sees unpublished evidence or raw storage object keys.
        var published = await db.Set<TaskEvidence>()
            .AsNoTracking()
            .Where(e => e.ProjectId == project.Id && e.TaskId == task.Id && e.ReviewState == "Published")
            .OrderBy(e => e.EvidenceVersion)
            .ThenBy(e => e.CreatedAt)
            .ToListAsync(ct);

        var maxVer = published.Count > 0 ? published.Max(e => e.EvidenceVersion) : 0;
        var items = published.Select(e => new
        {
            id = e.Id,
            taskId = e.TaskId,
            revisionNumber = e.EvidenceVersion,
            publishedAt = e.PublishedAt ?? e.CreatedAt,
            publishedBy = "Contractor PM",
            description = task.Title,
            photoUrls = new[] { $"/v1/owner/projects/{project.Id}/tasks/{task.Id}/evidence/{e.Id}/preview" },
            status = task.OwnerAccepted && e.EvidenceVersion == maxVer ? "Accepted" : "CurrentPublished",
            isCurrent = e.EvidenceVersion == maxVer,
            defectNoteAtRevision = task.OwnerIssueStatus != "None" ? task.OwnerIssueNote : null
        }).ToList();

        return Results.Ok(new { taskId = task.Id, items });
    }

    private static async Task<IResult> ListRevisionNotifications(
        string projectId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || actor is null || project is null) return error!;

        var notifications = await db.Set<Notification>()
            .AsNoTracking()
            .Where(n => n.RecipientUserId == actor.UserId && n.ProjectId == project.Id)
            .OrderByDescending(n => n.CreatedAt)
            .ToListAsync(ct);

        var items = notifications.Select(n => new
        {
            id = n.Id,
            projectId = n.ProjectId ?? project.Id,
            milestoneId = string.Empty,
            taskId = n.SourceEntityId ?? string.Empty,
            revisionNumber = 1,
            title = n.Title,
            message = n.Body,
            createdAt = n.CreatedAt,
            isRead = n.IsRead,
            readAt = n.ReadAt,
            category = n.Category,
            deepLinkRoute = n.DeepLinkRoute
        }).ToList();

        return Results.Ok(new { projectId = project.Id, items });
    }

    private static async Task<IResult> ListProjectNotifications(
        string projectId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || actor is null || project is null) return error!;

        var list = await db.Set<Notification>()
            .AsNoTracking()
            .Where(n => n.RecipientUserId == actor.UserId && n.ProjectId == project.Id)
            .OrderByDescending(n => n.CreatedAt)
            .ToListAsync(ct);

        return Results.Ok(new { projectId = project.Id, items = list.Select(MapNotificationDto) });
    }

    private static async Task<IResult> ListAllOwnerNotifications(
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var resolved = await TenderSessionActor.ResolveAsync(http, ct);
        if (!resolved.Authenticated || resolved.Actor is null) return Results.Unauthorized();
        if (resolved.Actor.Role != ActorRole.Owner) return Results.Forbid();

        var list = await db.Set<Notification>()
            .AsNoTracking()
            .Where(n => n.RecipientUserId == resolved.Actor.UserId
                && n.Category != "ChatOutbox"
                && n.Category != "AnnouncementDelivery")
            .OrderByDescending(n => n.CreatedAt)
            .ToListAsync(ct);

        return Results.Ok(new { items = list.Select(MapNotificationDto) });
    }

    private static async Task<IResult> MarkProjectNotificationRead(
        string projectId,
        string notificationId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || actor is null || project is null) return error!;

        var n = await db.Set<Notification>()
            .FirstOrDefaultAsync(x => x.Id == notificationId && x.RecipientUserId == actor.UserId && x.ProjectId == project.Id, ct);
        if (n is null) return Results.NotFound();

        if (!n.IsRead)
        {
            n.IsRead = true;
            n.ReadAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
        }

        return Results.Ok(MapNotificationDto(n));
    }

    private static async Task<IResult> MarkOwnerNotificationRead(
        string notificationId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var resolved = await TenderSessionActor.ResolveAsync(http, ct);
        if (!resolved.Authenticated || resolved.Actor is null) return Results.Unauthorized();
        if (resolved.Actor.Role != ActorRole.Owner) return Results.Forbid();

        var n = await db.Set<Notification>()
            .FirstOrDefaultAsync(x => x.Id == notificationId && x.RecipientUserId == resolved.Actor.UserId, ct);
        if (n is null) return Results.NotFound();

        if (!n.IsRead)
        {
            n.IsRead = true;
            n.ReadAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
        }

        return Results.Ok(MapNotificationDto(n));
    }

    private static async Task<IResult> MarkAllProjectNotificationsRead(
        string projectId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || actor is null || project is null) return error!;

        var unread = await db.Set<Notification>()
            .Where(n => n.RecipientUserId == actor.UserId && n.ProjectId == project.Id && !n.IsRead)
            .ToListAsync(ct);

        var now = DateTimeOffset.UtcNow;
        foreach (var n in unread)
        {
            n.IsRead = true;
            n.ReadAt = now;
        }
        if (unread.Count > 0) await db.SaveChangesAsync(ct);

        return Results.Ok(new { updatedCount = unread.Count });
    }

    private static async Task<IResult> MarkAllOwnerNotificationsRead(
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var resolved = await TenderSessionActor.ResolveAsync(http, ct);
        if (!resolved.Authenticated || resolved.Actor is null) return Results.Unauthorized();
        if (resolved.Actor.Role != ActorRole.Owner) return Results.Forbid();

        var unread = await db.Set<Notification>()
            .Where(n => n.RecipientUserId == resolved.Actor.UserId && !n.IsRead)
            .ToListAsync(ct);

        var now = DateTimeOffset.UtcNow;
        foreach (var n in unread)
        {
            n.IsRead = true;
            n.ReadAt = now;
        }
        if (unread.Count > 0) await db.SaveChangesAsync(ct);

        return Results.Ok(new { updatedCount = unread.Count });
    }

    private static async Task<IResult> ResolveProjectDeepLink(
        string projectId,
        string? route,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (_, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || project is null) return error!;

        return ValidateDeepLink(route, project.Id);
    }

    private static async Task<IResult> ResolveOwnerDeepLink(
        string? route,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var resolved = await TenderSessionActor.ResolveAsync(http, ct);
        if (!resolved.Authenticated || resolved.Actor is null) return Results.Unauthorized();
        if (resolved.Actor.Role != ActorRole.Owner) return Results.Forbid();

        var validation = ValidateDeepLink(route, expectedProjectId: null);
        if (validation is IStatusCodeHttpResult codeRes && codeRes.StatusCode != StatusCodes.Status200OK)
        {
            return validation;
        }

        // Verify referenced workspace project belongs to this Owner when present in route.
        var trimmed = (route ?? string.Empty).Trim();
        var segments = trimmed.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length >= 2 && segments[0].Equals("workspace", StringComparison.OrdinalIgnoreCase))
        {
            var routeProj = segments[1];
            var candidateIds = new List<string> { routeProj };
            if (Guid.TryParse(routeProj, out var g))
            {
                candidateIds.Add($"prj_{g:N}");
                candidateIds.Add(g.ToString("D"));
            }

            var ownsProject = await db.Projects.AnyAsync(
                p => candidateIds.Contains(p.Id) && p.OwnerUserId == resolved.Actor.UserId,
                ct);
            if (!ownsProject)
            {
                return Results.Json(
                    new { valid = false, resolvedRoute = (string?)null, error = "Target project not accessible." },
                    statusCode: StatusCodes.Status403Forbidden);
            }
        }

        return Results.Ok(new { valid = true, resolvedRoute = trimmed });
    }

    private static IResult ValidateDeepLink(string? route, string? expectedProjectId)
    {
        if (string.IsNullOrWhiteSpace(route))
        {
            return Results.BadRequest(new { valid = false, error = "route is required." });
        }

        var trimmed = route.Trim();
        if (!trimmed.StartsWith('/') ||
            trimmed.StartsWith("//", StringComparison.Ordinal) ||
            trimmed.Contains("://", StringComparison.Ordinal) ||
            trimmed.Contains("..", StringComparison.Ordinal) ||
            trimmed.Contains("javascript:", StringComparison.OrdinalIgnoreCase))
        {
            return Results.Json(
                new { valid = false, resolvedRoute = (string?)null, error = "External or malformed deep link rejected." },
                statusCode: StatusCodes.Status403Forbidden);
        }

        var normalized = trimmed;
        if (normalized.StartsWith("/projects/", StringComparison.OrdinalIgnoreCase))
        {
            var segs = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segs.Length >= 4 && segs[2].Equals("decisions", StringComparison.OrdinalIgnoreCase))
            {
                normalized = $"/workspace/{segs[1]}/actions/decisions/{segs[3]}";
            }
            else if (segs.Length >= 3 && segs[2].Equals("tenders", StringComparison.OrdinalIgnoreCase))
            {
                normalized = $"/project/{segs[1]}/tenders";
            }
        }

        var allowedPrefix =
            normalized.Equals("/projects", StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith("/projects/", StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith("/workspace/", StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith("/project/", StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith("/owner/", StringComparison.OrdinalIgnoreCase);

        if (!allowedPrefix)
        {
            return Results.Json(
                new { valid = false, resolvedRoute = (string?)null, error = "Unrecognized internal destination." },
                statusCode: StatusCodes.Status403Forbidden);
        }

        if (!string.IsNullOrWhiteSpace(expectedProjectId) &&
            normalized.StartsWith("/workspace/", StringComparison.OrdinalIgnoreCase))
        {
            var parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 &&
                !string.Equals(parts[1], expectedProjectId, StringComparison.OrdinalIgnoreCase))
            {
                // Also accept raw GUID when project ID is prj_<N>
                var matchesGuidAlias = Guid.TryParse(parts[1], out var g) &&
                    string.Equals(expectedProjectId, $"prj_{g:N}", StringComparison.OrdinalIgnoreCase);
                if (!matchesGuidAlias)
                {
                    return Results.Json(
                        new { valid = false, resolvedRoute = (string?)null, error = "Cross-project deep link rejected." },
                        statusCode: StatusCodes.Status403Forbidden);
                }
            }
        }

        return Results.Ok(new { valid = true, resolvedRoute = normalized });
    }

    private static async Task<IResult> ListDocumentRevisions(
        string projectId,
        string documentId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (_, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || project is null) return error!;

        var doc = await db.Set<ProjectDocument>()
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == documentId && d.ProjectId == project.Id && d.OwnerPublicationStatus == "Published", ct);
        if (doc is null) return Results.NotFound();

        var revisions = await db.Set<DocumentRevision>()
            .AsNoTracking()
            .Where(r => r.DocumentId == doc.Id && r.ProjectId == project.Id && r.PublicationState == "Published")
            .OrderBy(r => r.CreatedAt)
            .ToListAsync(ct);

        var fileAssetIds = revisions.Select(r => r.FileAssetId).Distinct().ToList();
        var assets = await db.Set<FileAsset>()
            .AsNoTracking()
            .Where(a => fileAssetIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, ct);

        var uploaderIds = revisions.Select(r => r.PublishedByPmUserId ?? r.UploadedByUserId).Distinct().ToList();
        var userNames = await db.Users
            .AsNoTracking()
            .Where(u => uploaderIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        var items = revisions.Select((r, idx) =>
        {
            assets.TryGetValue(r.FileAssetId, out var asset);
            var publisherId = r.PublishedByPmUserId ?? r.UploadedByUserId;
            var publisherName = userNames.TryGetValue(publisherId, out var name) ? name : "Contractor PM";
            var isLast = idx == revisions.Count - 1;
            var mime = asset?.MimeType ?? "application/pdf";
            return new
            {
                id = r.Id,
                documentId = r.DocumentId,
                revisionNumber = idx + 1,
                versionLabel = r.RevisionCode,
                publishedAt = r.PublishedAt ?? r.CreatedAt,
                publishedBy = publisherName,
                revisionNotes = $"{doc.Title} ({r.RevisionCode})",
                status = isLast ? "CurrentPublished" : "Superseded",
                publishedToOwner = true,
                isCurrent = isLast,
                requiresAcknowledgment = doc.RequiresOwnerAcknowledgement,
                isAcknowledged = r.AcknowledgedByOwnerAt is not null,
                acknowledgedAt = r.AcknowledgedByOwnerAt,
                fileUrl = $"/v1/owner/projects/{project.Id}/documents/{doc.Id}/revisions/{r.Id}/download",
                fileType = mime.Contains("pdf", StringComparison.OrdinalIgnoreCase) ? "PDF" : mime,
                fileSize = FormatByteSize(asset?.SizeBytes ?? 0),
                pageCount = 1
            };
        }).ToList();

        return Results.Ok(new { documentId = doc.Id, items });
    }

    private static async Task<IResult> ListDocumentComments(
        string projectId,
        string documentId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || actor is null || project is null) return error!;

        var doc = await db.Set<ProjectDocument>()
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == documentId && d.ProjectId == project.Id && d.OwnerPublicationStatus == "Published", ct);
        if (doc is null) return Results.NotFound();

        var revIds = await db.Set<DocumentRevision>()
            .AsNoTracking()
            .Where(r => r.DocumentId == doc.Id && r.ProjectId == project.Id && r.PublicationState == "Published")
            .OrderBy(r => r.CreatedAt)
            .Select(r => r.Id)
            .ToListAsync(ct);

        var revNumbers = revIds
            .Select((id, i) => new { id, rev = i + 1 })
            .ToDictionary(x => x.id, x => x.rev);

        var comments = await db.Set<DocumentComment>()
            .AsNoTracking()
            .Where(c => c.ProjectId == project.Id && revIds.Contains(c.DocumentRevisionId))
            .OrderBy(c => c.CreatedAt)
            .ToListAsync(ct);

        var senderIds = comments.Select(c => c.SenderUserId).Distinct().ToList();
        var users = await db.Users
            .AsNoTracking()
            .Where(u => senderIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, ct);

        var items = comments.Select(c =>
        {
            users.TryGetValue(c.SenderUserId, out var sender);
            var isOwner = c.SenderUserId == actor.UserId ||
                string.Equals(sender?.AccountCategory, "ProjectOwner", StringComparison.OrdinalIgnoreCase);
            return new
            {
                id = c.Id,
                documentId = doc.Id,
                documentRevisionId = c.DocumentRevisionId,
                revisionNumber = revNumbers.TryGetValue(c.DocumentRevisionId, out var revNo) ? revNo : (int?)null,
                authorName = sender?.FullName ?? (isOwner ? "Project Owner" : "Contractor PM"),
                authorRole = isOwner ? "Project Owner" : "Contractor PM",
                comment = c.CommentText,
                createdAt = c.CreatedAt,
                isOwner
            };
        }).ToList();

        return Results.Ok(new { documentId = doc.Id, items });
    }

    private static async Task<IResult> AddDocumentComment(
        string projectId,
        string documentId,
        OwnerDocumentCommentInput? input,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || actor is null || project is null) return error!;

        var text = (input?.Comment ?? input?.CommentText ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(text))
            return Results.BadRequest(new { title = "comment is required.", status = 400 });

        var doc = await db.Set<ProjectDocument>()
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == documentId && d.ProjectId == project.Id && d.OwnerPublicationStatus == "Published", ct);
        if (doc is null) return Results.NotFound();

        var publishedRevs = await db.Set<DocumentRevision>()
            .AsNoTracking()
            .Where(r => r.DocumentId == doc.Id && r.ProjectId == project.Id && r.PublicationState == "Published")
            .OrderBy(r => r.CreatedAt)
            .ToListAsync(ct);

        if (publishedRevs.Count == 0)
        {
            return Results.Conflict(new { title = "No published revision available for commenting.", code = "DOC_NO_PUBLISHED_REVISION" });
        }

        var targetRev = !string.IsNullOrWhiteSpace(input?.DocumentRevisionId)
            ? publishedRevs.FirstOrDefault(r => r.Id == input.DocumentRevisionId)
            : publishedRevs[^1];
        if (targetRev is null) return Results.NotFound(new { title = "Specified document revision not found." });

        var now = DateTimeOffset.UtcNow;
        var entity = new DocumentComment
        {
            Id = $"dcmt_{Guid.NewGuid():N}",
            DocumentRevisionId = targetRev.Id,
            ProjectId = project.Id,
            SenderUserId = actor.UserId,
            PageNumber = input?.PageNumber,
            CommentText = text,
            Visibility = "OwnerAndPm",
            CreatedAt = now
        };
        db.Set<DocumentComment>().Add(entity);
        await db.SaveChangesAsync(ct);

        var senderName = await db.Users.AsNoTracking()
            .Where(u => u.Id == actor.UserId)
            .Select(u => u.FullName)
            .FirstOrDefaultAsync(ct) ?? "Project Owner";
        var revIdx = publishedRevs.FindIndex(r => r.Id == targetRev.Id) + 1;

        var dto = new
        {
            id = entity.Id,
            documentId = doc.Id,
            documentRevisionId = entity.DocumentRevisionId,
            revisionNumber = revIdx,
            authorName = senderName,
            authorRole = "Project Owner",
            comment = entity.CommentText,
            createdAt = entity.CreatedAt,
            isOwner = true
        };
        return Results.Created($"/v1/owner/projects/{project.Id}/documents/{doc.Id}/comments/{entity.Id}", dto);
    }

    private static async Task<IResult> AcknowledgeDocumentRevision(
        string projectId,
        string documentId,
        string revisionId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (_, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || project is null) return error!;

        var doc = await db.Set<ProjectDocument>()
            .FirstOrDefaultAsync(d => d.Id == documentId && d.ProjectId == project.Id && d.OwnerPublicationStatus == "Published", ct);
        if (doc is null) return Results.NotFound();

        var revisions = await db.Set<DocumentRevision>()
            .Where(r => r.DocumentId == doc.Id && r.ProjectId == project.Id && r.PublicationState == "Published")
            .OrderBy(r => r.CreatedAt)
            .ToListAsync(ct);

        var rev = revisions.FirstOrDefault(r => r.Id == revisionId);
        if (rev is null) return Results.NotFound();

        var revIndex = revisions.FindIndex(r => r.Id == rev.Id);
        var isCurrent = revIndex == revisions.Count - 1;
        if (!isCurrent)
        {
            return Results.Conflict(new { title = "Only the current published revision may be acknowledged.", code = "DOC_SUPERSEDED_REVISION" });
        }

        var now = DateTimeOffset.UtcNow;
        rev.AcknowledgedByOwnerAt ??= now;
        doc.AcknowledgedByOwnerAt ??= now;
        doc.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        return Results.Ok(new
        {
            id = rev.Id,
            documentId = doc.Id,
            revisionNumber = revIndex + 1,
            versionLabel = rev.RevisionCode,
            publishedAt = rev.PublishedAt ?? rev.CreatedAt,
            publishedBy = "Contractor PM",
            status = "CurrentPublished",
            publishedToOwner = true,
            isCurrent = true,
            requiresAcknowledgment = doc.RequiresOwnerAcknowledgement,
            isAcknowledged = true,
            acknowledgedAt = rev.AcknowledgedByOwnerAt
        });
    }

    private static async Task<IResult> DownloadDocumentRevision(
        string projectId,
        string documentId,
        string revisionId,
        HttpContext http,
        BuildZyncDbContext db,
        BuildZync.Application.Abstractions.IObjectStorageService storage,
        CancellationToken ct)
    {
        var (_, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || project is null) return error!;

        var doc = await db.Set<ProjectDocument>()
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == documentId && d.ProjectId == project.Id && d.OwnerPublicationStatus == "Published", ct);
        if (doc is null) return Results.NotFound();

        var rev = await db.Set<DocumentRevision>()
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == revisionId && r.DocumentId == doc.Id && r.ProjectId == project.Id && r.PublicationState == "Published", ct);
        if (rev is null) return Results.NotFound();

        var asset = await db.Set<FileAsset>()
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == rev.FileAssetId, ct);

        byte[]? storedBytes = null;
        string? presignedDownloadUrl = null;
        if (asset is not null && asset.StorageState is "Active" or "Stored")
        {
            storedBytes = await storage.TryReadBytesAsync(asset.ObjectKey, ct);
            if (storedBytes is { Length: > 0 } || storage.IsRemotePresign)
            {
                var safeName = asset.ObjectKey.Split('/').LastOrDefault() ?? $"{doc.DocCode}_{rev.RevisionCode}.pdf";
                var grant = await storage.CreatePresignedDownloadAsync(
                    new BuildZync.Application.Abstractions.PresignedDownloadRequest(
                        asset.Id,
                        asset.ObjectKey,
                        safeName,
                        asset.MimeType,
                        Inline: false,
                        TimeSpan.FromSeconds(Math.Clamp(storage.Options.PresignDownloadExpirySeconds, 60, 1800))),
                    ct);
                presignedDownloadUrl = grant.DownloadUrl;
            }
        }

        if (storedBytes is { Length: > 0 } && asset is not null)
        {
            var realFileName = asset.ObjectKey.Split('/').LastOrDefault() ?? $"{doc.DocCode}_{rev.RevisionCode}.pdf";
            return Results.Ok(new
            {
                revisionId = rev.Id,
                documentId = doc.Id,
                fileAssetId = asset.Id,
                fileName = realFileName,
                mimeType = asset.MimeType,
                sizeBytes = storedBytes.LongLength,
                downloadUrl = presignedDownloadUrl,
                storageProvider = storage.ProviderName,
                contentBase64 = Convert.ToBase64String(storedBytes)
            });
        }

        if (asset is not null && !string.IsNullOrWhiteSpace(presignedDownloadUrl))
        {
            var realFileName = asset.ObjectKey.Split('/').LastOrDefault() ?? $"{doc.DocCode}_{rev.RevisionCode}.pdf";
            return Results.Ok(new
            {
                revisionId = rev.Id,
                documentId = doc.Id,
                fileAssetId = asset.Id,
                fileName = realFileName,
                mimeType = asset.MimeType,
                sizeBytes = asset.SizeBytes,
                downloadUrl = presignedDownloadUrl,
                storageProvider = storage.ProviderName,
                contentBase64 = (string?)null
            });
        }

        var fileName = $"{doc.DocCode}_{rev.RevisionCode}.txt";
        var summaryContent = $"BuildZync Controlled Document\nCode: {doc.DocCode}\nTitle: {doc.Title}\nRevision: {rev.RevisionCode}\nPublishedAt: {rev.PublishedAt ?? rev.CreatedAt:O}\n";
        var bytes = Encoding.UTF8.GetBytes(summaryContent);

        return Results.Ok(new
        {
            revisionId = rev.Id,
            documentId = doc.Id,
            fileAssetId = asset?.Id,
            fileName,
            mimeType = asset?.MimeType ?? "text/plain",
            sizeBytes = asset?.SizeBytes ?? bytes.LongLength,
            downloadUrl = presignedDownloadUrl,
            storageProvider = storage.ProviderName,
            contentBase64 = Convert.ToBase64String(bytes)
        });
    }

    private static async Task<IResult> RejectOwnerClaim(
        string projectId,
        string claimId,
        OwnerClaimRejectInput? input,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (_, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || project is null) return error!;

        var reason = (input?.Reason ?? input?.RejectionReason ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(reason))
            return Results.BadRequest(new { title = "Rejection reason is required.", status = 400 });

        var claim = await db.Set<CommercialMilestoneClaim>()
            .FirstOrDefaultAsync(c => c.Id == claimId && c.ProjectId == project.Id, ct);
        if (claim is null) return Results.NotFound();

        if (!claim.Status.Equals("Submitted", StringComparison.OrdinalIgnoreCase) &&
            !claim.Status.Equals("OwnerReview", StringComparison.OrdinalIgnoreCase) &&
            !claim.Status.Equals("ClarificationRequested", StringComparison.OrdinalIgnoreCase))
        {
            return Results.Conflict(new { title = $"Claim in status '{claim.Status}' cannot be rejected.", code = "CLAIM_INVALID_STATE" });
        }

        claim.Status = "Rejected";
        claim.RejectionReason = reason;
        claim.RowVersion += 1;
        await MarkLinkedMaterialRequestsRejectedAsync(db, project.Id, null, claim.Id, reason, ct);
        await db.SaveChangesAsync(ct);

        return Results.Ok(claim);
    }

    private static async Task<IResult> CreateOwnerScopeChangeRequest(
        string projectId,
        OwnerScopeChangeInput? input,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || actor is null || project is null) return error!;

        var title = input?.Title?.Trim() ?? string.Empty;
        var description = input?.Description?.Trim() ?? string.Empty;
        var reason = input?.Reason?.Trim() ?? string.Empty;
        var workItem = string.IsNullOrWhiteSpace(input?.WorkItem) ? "General Scope" : input!.WorkItem!.Trim();

        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(description))
            return Results.BadRequest(new { title = "title and description are required.", status = 400 });

        var seq = await db.Set<VariationRequest>().CountAsync(v => v.ProjectId == project.Id, ct) + 1;
        var shortProj = project.Id.Length >= 4 ? project.Id[^4..].ToUpperInvariant() : "PROJ";
        var requestCode = $"VAR-{shortProj}-{seq:000}";
        while (await db.Set<VariationRequest>().AnyAsync(v => v.RequestCode == requestCode, ct))
        {
            seq++;
            requestCode = $"VAR-{shortProj}-{seq:000}";
        }

        var now = DateTimeOffset.UtcNow;
        var combinedDesc = string.IsNullOrWhiteSpace(reason)
            ? $"[{workItem}] {description}"
            : $"[{workItem}] {description} — Reason: {reason}";

        var variation = new VariationRequest
        {
            Id = $"var_{Guid.NewGuid():N}",
            ProjectId = project.Id,
            RequestCode = requestCode,
            Title = title.Length > 200 ? title[..200] : title,
            Description = combinedDesc,
            CostImpactMinorUnits = 0L,
            TimeImpactDays = input?.DesiredScheduleShiftDays ?? 0,
            InitiatorRole = "Owner",
            InitiatorUserId = actor.UserId,
            Status = "Proposed",
            OwnerApprovalStatus = "Pending",
            ContractorApprovalStatus = "Pending",
            AppliedToContract = false,
            CreatedAt = now,
            RowVersion = 1L
        };

        db.Set<VariationRequest>().Add(variation);
        await db.SaveChangesAsync(ct);

        return Results.Created($"/v1/owner/projects/{project.Id}/variations/{variation.Id}", new
        {
            id = variation.Id,
            projectId = variation.ProjectId,
            variationNumber = variation.RequestCode,
            requestCode = variation.RequestCode,
            title = variation.Title,
            workItem,
            description,
            reason,
            initiator = "owner",
            initiatorRole = variation.InitiatorRole,
            status = "proposed",
            version = (int)variation.RowVersion,
            createdAt = variation.CreatedAt,
            assessedScheduleDays = variation.TimeImpactDays,
            appliedToContract = variation.AppliedToContract
        });
    }

    private static async Task<IResult> RequestVariationClarification(
        string projectId,
        string variationId,
        OwnerVariationClarifyInput? input,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (_, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || project is null) return error!;

        var note = (input?.ClarificationNote ?? input?.Note ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(note))
            return Results.BadRequest(new { title = "clarificationNote is required.", status = 400 });

        var variation = await db.Set<VariationRequest>()
            .FirstOrDefaultAsync(v => v.Id == variationId && v.ProjectId == project.Id, ct);
        if (variation is null) return Results.NotFound();

        if (variation.Status.Equals("Approved", StringComparison.OrdinalIgnoreCase) ||
            variation.Status.Equals("Rejected", StringComparison.OrdinalIgnoreCase) ||
            variation.Status.Equals("Withdrawn", StringComparison.OrdinalIgnoreCase) ||
            variation.Status.Equals("Completed", StringComparison.OrdinalIgnoreCase))
        {
            return Results.Conflict(new { title = $"Variation in status '{variation.Status}' cannot receive clarification.", code = "VAR_INVALID_STATE" });
        }

        variation.Status = "ClarificationRequested";
        variation.RejectionReason = note;
        variation.RowVersion += 1;
        await db.SaveChangesAsync(ct);

        return Results.Ok(variation);
    }

    private static async Task<IResult> WithdrawOwnerVariation(
        string projectId,
        string variationId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || actor is null || project is null) return error!;

        var variation = await db.Set<VariationRequest>()
            .FirstOrDefaultAsync(v => v.Id == variationId && v.ProjectId == project.Id, ct);
        if (variation is null) return Results.NotFound();

        if (!string.Equals(variation.InitiatorRole, "Owner", StringComparison.OrdinalIgnoreCase))
            return Results.Forbid();

        if (variation.Status.Equals("Approved", StringComparison.OrdinalIgnoreCase) ||
            variation.Status.Equals("Rejected", StringComparison.OrdinalIgnoreCase) ||
            variation.Status.Equals("Withdrawn", StringComparison.OrdinalIgnoreCase) ||
            variation.Status.Equals("Completed", StringComparison.OrdinalIgnoreCase))
        {
            return Results.Conflict(new { title = $"Variation in status '{variation.Status}' cannot be withdrawn.", code = "VAR_INVALID_STATE" });
        }

        variation.Status = "Withdrawn";
        variation.OwnerApprovalStatus = "Withdrawn";
        variation.RowVersion += 1;
        await db.SaveChangesAsync(ct);

        return Results.Ok(variation);
    }

    private static async Task<IResult> RejectDecisionOptions(
        string projectId,
        string decisionId,
        OwnerDecisionRejectInput? input,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (_, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || project is null) return error!;

        var reason = (input?.Reason ?? input?.RejectionReason ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(reason))
            return Results.BadRequest(new { title = "Rejection reason is required.", status = 400 });

        var decision = await db.Set<OwnerDecisionItem>()
            .FirstOrDefaultAsync(d => d.Id == decisionId && d.ProjectId == project.Id, ct);
        if (decision is null) return Results.NotFound();

        if (!string.Equals(decision.Status, "Pending", StringComparison.OrdinalIgnoreCase))
            return Results.Conflict(new { title = $"Decision in status '{decision.Status}' cannot be rejected.", code = "DEC_INVALID_STATE" });

        var opts = await db.Set<DecisionOption>()
            .Where(o => o.DecisionItemId == decision.Id)
            .ToListAsync(ct);
        foreach (var opt in opts) opt.IsSelected = false;

        decision.Status = "Rejected";
        decision.SelectedOptionId = null;
        decision.OwnerChoiceNote = reason;
        decision.DecisionMadeAt = DateTimeOffset.UtcNow;
        decision.RowVersion += 1;

        await MarkLinkedMaterialRequestsRejectedAsync(db, project.Id, decision.Id, null, reason, ct);
        await db.SaveChangesAsync(ct);

        return Results.Ok(decision);
    }

    private static async Task<IResult> DecideStandardMaterial(
        string projectId,
        string decisionId,
        OwnerStandardMaterialDecisionInput? input,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (_, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || project is null) return error!;

        var approved = input?.Approved ?? true;
        var noteText = (input?.Notes ?? input?.Reason ?? string.Empty).Trim();
        if (!approved && string.IsNullOrWhiteSpace(noteText))
            return Results.BadRequest(new { title = "Reason is required when rejecting standard material specification.", status = 400 });

        var decision = await db.Set<OwnerDecisionItem>()
            .FirstOrDefaultAsync(d => d.Id == decisionId && d.ProjectId == project.Id, ct);
        if (decision is null) return Results.NotFound();

        if (!string.Equals(decision.Status, "Pending", StringComparison.OrdinalIgnoreCase))
            return Results.Conflict(new { title = $"Decision in status '{decision.Status}' is already resolved.", code = "DEC_INVALID_STATE" });

        decision.Status = approved ? "Approved" : "Rejected";
        decision.OwnerChoiceNote = string.IsNullOrWhiteSpace(noteText) ? (approved ? "Approved by Owner" : null) : noteText;
        decision.DecisionMadeAt = DateTimeOffset.UtcNow;
        decision.RowVersion += 1;
        if (!approved)
        {
            await MarkLinkedMaterialRequestsRejectedAsync(db, project.Id, decision.Id, null, noteText, ct);
        }
        await db.SaveChangesAsync(ct);

        return Results.Ok(decision);
    }

    private static async Task MarkLinkedMaterialRequestsRejectedAsync(
        BuildZyncDbContext db,
        string projectId,
        string? decisionId,
        string? claimId,
        string reason,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(decisionId) && string.IsNullOrWhiteSpace(claimId))
            return;

        var linkedReqs = await db.Set<MaterialRequest>()
            .Where(r => r.ProjectId == projectId &&
                        ((!string.IsNullOrWhiteSpace(decisionId) && r.LinkedDecisionId == decisionId) ||
                         (!string.IsNullOrWhiteSpace(claimId) && r.LinkedClaimId == claimId)))
            .ToListAsync(ct);

        var formattedNote = reason.StartsWith("Rejected by Owner:", StringComparison.OrdinalIgnoreCase)
            ? reason
            : $"Rejected by Owner: {reason}";

        foreach (var mr in linkedReqs)
        {
            if (mr.Status is "Ordered" or "Fulfilled")
                continue;

            mr.Status = "Rejected";
            if (!string.IsNullOrWhiteSpace(decisionId) || mr.RequiresOwnerSelection)
                mr.SelectionStatus = "RejectedByOwner";
            mr.PmDecisionNotes = formattedNote;
        }
    }

    private static async Task<IResult> RecordMaterialAdvanceRemittance(
        string projectId,
        string decisionId,
        OwnerMaterialAdvanceRemittanceInput? input,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (_, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || project is null) return error!;

        if (input is null || string.IsNullOrWhiteSpace(input.ReferenceNumber))
            return Results.BadRequest(new { title = "referenceNumber is required.", status = 400 });

        var decision = await db.Set<OwnerDecisionItem>()
            .FirstOrDefaultAsync(d => d.Id == decisionId && d.ProjectId == project.Id, ct);
        if (decision is null) return Results.NotFound();

        if (string.Equals(decision.Status, "Rejected", StringComparison.OrdinalIgnoreCase))
            return Results.Conflict(new { title = "Cannot record advance payment for a rejected decision.", code = "DEC_INVALID_STATE" });

        decision.Status = "PaymentSent";
        var remittanceNote = $"Advance Ref: {input.ReferenceNumber.Trim()}";
        if (!string.IsNullOrWhiteSpace(input.ReceiptName))
            remittanceNote += $" | Receipt: {input.ReceiptName.Trim()}";
        if (input.AmountMinorUnits is > 0)
            remittanceNote += $" | AmountMinorUnits: {input.AmountMinorUnits.Value}";
        decision.OwnerChoiceNote = string.IsNullOrWhiteSpace(decision.OwnerChoiceNote)
            ? remittanceNote
            : $"{decision.OwnerChoiceNote} ({remittanceNote})";
        decision.DecisionMadeAt ??= DateTimeOffset.UtcNow;
        decision.RowVersion += 1;

        var linkedReqs = await db.Set<MaterialRequest>()
            .Where(r => r.ProjectId == project.Id && r.LinkedDecisionId == decision.Id)
            .ToListAsync(ct);
        var linkedClaimIds = linkedReqs
            .Where(r => !string.IsNullOrWhiteSpace(r.LinkedClaimId))
            .Select(r => r.LinkedClaimId!)
            .Distinct()
            .ToList();
        if (input.AmountMinorUnits is > 0)
        {
            var trimmedRef = input.ReferenceNumber.Trim();
            MilestoneClaim? claim = null;
            if (linkedClaimIds.Count > 0)
            {
                claim = await db.Set<MilestoneClaim>().FirstOrDefaultAsync(c => linkedClaimIds.Contains(c.Id) && c.ProjectId == project.Id, ct);
            }
            if (claim is null)
            {
                var seq = await db.Set<MilestoneClaim>().CountAsync(c => c.ProjectId == project.Id, ct) + 1;
                var claimSuffix = (project.Id.Length >= 4 ? project.Id[^4..] : project.Id).ToUpperInvariant();
                string claimNumber;
                do
                {
                    claimNumber = $"CLM-{claimSuffix}-{seq:000}";
                    seq++;
                }
                while (await db.Set<MilestoneClaim>().AnyAsync(c => c.ProjectId == project.Id && c.ClaimNumber == claimNumber, ct));

                var now = DateTimeOffset.UtcNow;
                var primaryReq = linkedReqs.FirstOrDefault();
                claim = new MilestoneClaim
                {
                    Id = "clm_" + Guid.NewGuid().ToString("N")[..14],
                    ProjectId = project.Id,
                    MilestoneId = decision.MilestoneId,
                    ClaimNumber = claimNumber,
                    ClaimType = "MaterialAdvance",
                    SourceReferenceId = primaryReq?.Id ?? decision.Id,
                    BaseAmountMinorUnits = input.AmountMinorUnits.Value,
                    VariationAmountMinorUnits = 0L,
                    UnforeseenAmountMinorUnits = 0L,
                    TotalClaimedMinorUnits = input.AmountMinorUnits.Value,
                    Status = "PaidSent",
                    SubmittedAt = now,
                    ApprovedAt = now,
                    CreatedAt = now
                };
                db.Set<MilestoneClaim>().Add(claim);
                if (primaryReq is not null)
                {
                    primaryReq.LinkedClaimId = claim.Id;
                }
            }

            var duplicateRef = await db.Set<ExternalPaymentRecord>().AsNoTracking()
                .AnyAsync(p => p.ClaimId == claim.Id && p.PaymentRef == trimmedRef, ct);
            if (!duplicateRef)
            {
                db.Set<ExternalPaymentRecord>().Add(new ExternalPaymentRecord
                {
                    Id = "pay_" + Guid.NewGuid().ToString("N")[..14],
                    ClaimId = claim.Id,
                    ProjectId = project.Id,
                    PaymentRef = trimmedRef,
                    PaymentMethod = string.IsNullOrWhiteSpace(input.PaymentMethod) ? "BankTransfer" : input.PaymentMethod.Trim(),
                    BankName = string.IsNullOrWhiteSpace(input.BankName) ? "Bank Transfer" : input.BankName.Trim(),
                    AmountPaidMinorUnits = input.AmountMinorUnits.Value,
                    PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow),
                    SlipFileAssetId = string.IsNullOrWhiteSpace(input.SlipFileAssetId) ? null : input.SlipFileAssetId.Trim(),
                    SlipImageUrl = !string.IsNullOrWhiteSpace(input.SlipImageUrl)
                        ? input.SlipImageUrl.Trim()
                        : (!string.IsNullOrWhiteSpace(input.SlipFileAssetId)
                            ? $"/v1/files/{Uri.EscapeDataString(input.SlipFileAssetId.Trim())}/download-url"
                            : input.ReceiptName?.Trim()),
                    PmVerificationStatus = "Pending",
                    Notes = string.IsNullOrWhiteSpace(input.ReceiptName) ? "Material Full Payment Remittance" : input.ReceiptName.Trim(),
                    CreatedAt = DateTimeOffset.UtcNow
                });
                claim.Status = "PaidSent";
                claim.RowVersion += 1;
            }
        }
        await db.SaveChangesAsync(ct);

        return Results.Ok(decision);
    }

    private static async Task<IResult> TranslateChatMessage(
        string projectId,
        OwnerChatTranslateInput? input,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (_, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || project is null) return error!;

        var targetLocale = NormalizeLocale(input?.TargetLocale);
        ProjectChatMessage? msg = null;
        if (!string.IsNullOrWhiteSpace(input?.MessageId))
        {
            msg = await db.Set<ProjectChatMessage>()
                .FirstOrDefaultAsync(m => m.Id == input.MessageId && m.ProjectId == project.Id, ct);
        }

        var sourceText = !string.IsNullOrWhiteSpace(input?.Text) ? input!.Text!.Trim() : (msg?.BodyText ?? string.Empty);
        if (string.IsNullOrWhiteSpace(sourceText))
            return Results.BadRequest(new { title = "messageId or text is required.", status = 400 });

        var translations = BuildTrilingualMap(sourceText);
        var translatedText = translations.TryGetValue(targetLocale, out var localized) ? localized : translations["en"];

        if (msg is not null)
        {
            msg.AiTranslationJson = JsonSerializer.Serialize(translations);
            await db.SaveChangesAsync(ct);
        }

        return Results.Ok(new
        {
            messageId = msg?.Id ?? input?.MessageId ?? string.Empty,
            targetLocale,
            translatedText,
            translations,
            isAdvisory = true
        });
    }

    private static async Task<IResult> FormalizeChatDraft(
        string projectId,
        OwnerChatFormalizeInput? input,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (_, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || project is null) return error!;

        var raw = input?.DraftText?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
            return Results.BadRequest(new { title = "draftText is required.", status = 400 });

        var locale = NormalizeLocale(input?.TargetLocale);
        var normalizedSentence = raw.EndsWith('.') || raw.EndsWith('?') || raw.EndsWith('!') ? raw : $"{raw}.";
        var formalized = locale switch
        {
            "si" => $"[ව්‍යාපෘති කළමනාකරණ දැනුම්දීම - {project.Title}] කරුණාකර සටහන් කර ගන්න: {normalizedSentence}",
            "ta" => $"[திட்ட மேலாண்மை அறிவிப்பு - {project.Title}] தயவுசெய்து கவனிக்கவும்: {normalizedSentence}",
            _ => $"Regarding {project.Title}, please confirm and record the following project instruction: {normalizedSentence}"
        };

        return Results.Ok(new
        {
            originalText = raw,
            targetLocale = locale,
            formalizedText = formalized,
            isAdvisory = true
        });
    }

    private static async Task<IResult> GetDigitalHandoverPackage(
        string projectId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || actor is null || project is null) return error!;

        var handover = await db.Set<BuildZync.Domain.Modules.Commercial.DigitalHandover>()
            .AsNoTracking()
            .FirstOrDefaultAsync(h => h.ProjectId == project.Id, ct);
        if (handover is null) return Results.NotFound();

        return Results.Ok(await BuildHandoverPackageDtoAsync(project, handover, actor.UserId, db, ct));
    }

    private static async Task<IResult> ListHandoverEvents(
        string projectId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || actor is null || project is null) return error!;

        var handover = await db.Set<BuildZync.Domain.Modules.Commercial.DigitalHandover>()
            .AsNoTracking()
            .FirstOrDefaultAsync(h => h.ProjectId == project.Id, ct);
        if (handover is null) return Results.NotFound();

        var events = await db.Set<HandoverEvent>()
            .AsNoTracking()
            .Where(e => e.HandoverId == handover.Id && e.ProjectId == project.Id)
            .OrderBy(e => e.OccurredAt)
            .ToListAsync(ct);

        var items = events.Select((e, idx) => new
        {
            id = e.Id,
            packageId = e.HandoverId,
            version = idx + 1,
            eventType = MapHandoverEventType(e.EventType),
            actorRole = e.ActorUserId == actor.UserId ? "Project Owner" : "Contractor PM",
            timestamp = e.OccurredAt,
            summary = e.EventType,
            details = e.Reason
        }).ToList();

        return Results.Ok(new { handoverId = handover.Id, items });
    }

    private static async Task<IResult> ReturnHandoverForRectification(
        string projectId,
        OwnerHandoverReturnInput? input,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || actor is null || project is null) return error!;
        if (await BuildZync.Api.Endpoints.Shared.ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, project.Id, ct, allowDuringHandover: true) is { } blocked)
            return blocked;

        var reason = (input?.Reason ?? input?.ReturnReason ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(reason))
            return Results.BadRequest(new { title = "returnReason is required.", status = 400 });

        var handover = await db.Set<BuildZync.Domain.Modules.Commercial.DigitalHandover>()
            .FirstOrDefaultAsync(h => h.ProjectId == project.Id, ct);
        if (handover is null) return Results.NotFound();

        if (handover.Status.Equals("Accepted", StringComparison.OrdinalIgnoreCase) ||
            handover.Status.Equals("Completed", StringComparison.OrdinalIgnoreCase))
        {
            return Results.Conflict(new { title = "Accepted handover cannot be returned.", code = "HND_ALREADY_ACCEPTED" });
        }

        var now = DateTimeOffset.UtcNow;
        handover.Status = "ReturnedForRectification";
        handover.ReturnReason = reason;

        db.Set<HandoverEvent>().Add(new HandoverEvent
        {
            Id = $"hevt_{Guid.NewGuid():N}",
            HandoverId = handover.Id,
            ProjectId = project.Id,
            EventType = "Returned",
            ActorUserId = actor.UserId,
            Reason = reason,
            OccurredAt = now
        });

        await db.SaveChangesAsync(ct);
        return Results.Ok(await BuildHandoverPackageDtoAsync(project, handover, actor.UserId, db, ct));
    }

    private static async Task<IResult> ListOwnerReviews(
        string projectId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || actor is null || project is null) return error!;

        var reviews = await db.Set<ContractorReview>()
            .AsNoTracking()
            .Where(r => r.ProjectId == project.Id && (r.OwnerUserId == actor.UserId || r.IsPublic))
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(ct);

        return Results.Ok(new { projectId = project.Id, items = reviews });
    }

    private static async Task<IResult> SubmitContractorReview(
        string projectId,
        OwnerContractorReviewInput? input,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, project, error) = await ResolveOwnedProjectAsync(projectId, http, db, ct);
        if (error is not null || actor is null || project is null) return error!;

        var reviewText = (input?.Comment ?? input?.ReviewText ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(reviewText))
            return Results.BadRequest(new { title = "comment is required for contractor review.", status = 400 });

        var overall = input?.RatingOverall ?? (input?.OverallRating is double d ? (int)Math.Clamp(Math.Round(d), 1, 5) : 0);
        if (overall is < 1 or > 5)
            return Results.BadRequest(new { title = "overallRating must be between 1 and 5.", status = 400 });

        var orgId = project.AwardedContractorOrgId;
        if (string.IsNullOrWhiteSpace(orgId))
        {
            orgId = await db.Set<Agreement>()
                .AsNoTracking()
                .Where(a => a.ProjectId == project.Id)
                .OrderByDescending(a => a.CreatedAt)
                .Select(a => a.OrgId)
                .FirstOrDefaultAsync(ct);
        }

        if (string.IsNullOrWhiteSpace(orgId))
        {
            return Results.Conflict(new
            {
                title = "Cannot submit review without an awarded contractor organisation on this project.",
                code = "REVIEW_CONTRACTOR_ORG_REQUIRED"
            });
        }

        int ClampRating(int? val, int fallback) => Math.Clamp(val ?? fallback, 1, 5);
        var punctuality = ClampRating(input?.RatingPunctuality ?? input?.PunctualityRating, overall);
        var quality = ClampRating(input?.RatingQuality ?? input?.QualityRating, overall);
        var budget = ClampRating(input?.RatingBudget ?? input?.BudgetRating, overall);
        var reviewTitle = string.IsNullOrWhiteSpace(input?.ReviewTitle)
            ? $"Verified Review — {project.Title}"
            : input!.ReviewTitle!.Trim();
        if (reviewTitle.Length > 180) reviewTitle = reviewTitle[..180];

        var existing = await db.Set<ContractorReview>()
            .FirstOrDefaultAsync(r => r.ProjectId == project.Id && r.OwnerUserId == actor.UserId, ct);

        if (existing is null)
        {
            existing = new ContractorReview
            {
                Id = $"rev_{Guid.NewGuid():N}",
                ProjectId = project.Id,
                OrgId = orgId,
                OwnerUserId = actor.UserId,
                RatingOverall = overall,
                RatingPunctuality = punctuality,
                RatingQuality = quality,
                RatingBudget = budget,
                ReviewTitle = reviewTitle,
                ReviewText = reviewText,
                IsPublic = input?.IsPublic ?? true,
                VerifiedByPlatform = true,
                CreatedAt = DateTimeOffset.UtcNow
            };
            db.Set<ContractorReview>().Add(existing);
        }
        else
        {
            existing.RatingOverall = overall;
            existing.RatingPunctuality = punctuality;
            existing.RatingQuality = quality;
            existing.RatingBudget = budget;
            existing.ReviewTitle = reviewTitle;
            existing.ReviewText = reviewText;
            existing.IsPublic = input?.IsPublic ?? existing.IsPublic;
        }

        await db.SaveChangesAsync(ct);

        // Keep Organisation aggregate rating stats synchronized in PostgreSQL.
        var org = await db.Organisations.FirstOrDefaultAsync(o => o.Id == orgId, ct);
        if (org is not null)
        {
            var orgRatings = await db.Set<ContractorReview>()
                .AsNoTracking()
                .Where(r => r.OrgId == orgId && r.IsPublic && r.RatingOverall != null)
                .Select(r => r.RatingOverall!.Value)
                .ToListAsync(ct);

            if (orgRatings.Count > 0)
            {
                org.ReviewCount = orgRatings.Count;
                org.RatingAvg = Math.Round((decimal)orgRatings.Average(), 2);
                await db.SaveChangesAsync(ct);
            }
        }

        var handover = await db.Set<BuildZync.Domain.Modules.Commercial.DigitalHandover>()
            .AsNoTracking()
            .FirstOrDefaultAsync(h => h.ProjectId == project.Id, ct);

        if (handover is not null)
        {
            return Results.Ok(await BuildHandoverPackageDtoAsync(project, handover, actor.UserId, db, ct));
        }

        return Results.Ok(new
        {
            id = existing.Id,
            projectId = existing.ProjectId,
            orgId = existing.OrgId,
            ownerRating = (double?)existing.RatingOverall,
            punctualityRating = existing.RatingPunctuality,
            qualityRating = existing.RatingQuality,
            budgetRating = existing.RatingBudget,
            ownerReviewComment = existing.ReviewText,
            isReviewVerifiedByPlatform = existing.VerifiedByPlatform,
            createdAt = existing.CreatedAt
        });
    }

    private static async Task<object> BuildHandoverPackageDtoAsync(
        Project project,
        BuildZync.Domain.Modules.Commercial.DigitalHandover handover,
        string ownerUserId,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var events = await db.Set<HandoverEvent>()
            .AsNoTracking()
            .Where(e => e.HandoverId == handover.Id && e.ProjectId == project.Id)
            .OrderBy(e => e.OccurredAt)
            .ToListAsync(ct);

        var publishedDocs = await db.Set<ProjectDocument>()
            .AsNoTracking()
            .Where(d => d.ProjectId == project.Id && d.OwnerPublicationStatus == "Published")
            .OrderBy(d => d.CreatedAt)
            .ToListAsync(ct);

        var outstandingDefects = await db.Set<ProjectTask>()
            .AsNoTracking()
            .Where(t => t.ProjectId == project.Id && t.OwnerIssueStatus != "None" && !t.OwnerAccepted)
            .Select(t => $"{t.TaskCode}: {t.OwnerIssueNote ?? t.Title}")
            .ToListAsync(ct);

        var review = await db.Set<ContractorReview>()
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.ProjectId == project.Id && r.OwnerUserId == ownerUserId, ct);

        var checklistItems = new List<object>();
        var warrantyDocs = new List<object>();
        var asBuiltDrawings = new List<object>();
        var operationManuals = new List<object>();

        var snapshotJson = events
            .Where(e => e.EventType == "PackageMetadataSnapshot" && !string.IsNullOrWhiteSpace(e.Reason))
            .Select(e => e.Reason!)
            .LastOrDefault();

        if (!string.IsNullOrWhiteSpace(snapshotJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(snapshotJson);
                var root = doc.RootElement;

                static string GetStr(JsonElement el, string prop, string fallback = "") =>
                    el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String
                        ? (v.GetString() ?? fallback)
                        : fallback;

                if (root.TryGetProperty("checklistItems", out var chkEl) && chkEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in chkEl.EnumerateArray())
                    {
                        var isComp = item.TryGetProperty("isCompleted", out var compProp) && compProp.ValueKind == JsonValueKind.True;
                        var isReq = !item.TryGetProperty("isRequired", out var reqProp) || reqProp.ValueKind == JsonValueKind.True;
                        var title = GetStr(item, "title", "Closeout Requirement");
                        checklistItems.Add(new
                        {
                            id = GetStr(item, "id", $"chk_{Guid.NewGuid():N}"),
                            title,
                            description = GetStr(item, "description"),
                            isCompleted = isComp,
                            isRequired = isReq,
                            documentTitle = GetStr(item, "linkedDocTitle", title),
                            documentSubtitle = GetStr(item, "category", "Handover"),
                            authorOrIssuer = GetStr(item, "completedByName", "Contractor PM"),
                            documentType = GetStr(item, "linkedDocType", GetStr(item, "category", "Document"))
                        });
                    }
                }

                if (root.TryGetProperty("warranties", out var warEl) && warEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var w in warEl.EnumerateArray())
                    {
                        var yrs = w.TryGetProperty("durationYears", out var yEl) && yEl.TryGetInt32(out var y) ? y : 1;
                        var fileName = GetStr(w, "fileName", "Warranty-Certificate.pdf");
                        var docUrl = GetStr(w, "documentUrl");
                        warrantyDocs.Add(new
                        {
                            id = GetStr(w, "id", $"war_{Guid.NewGuid():N}"),
                            title = GetStr(w, "title", "Manufacturer Warranty"),
                            documentType = "Warranty",
                            category = "warranty",
                            version = 1,
                            publicationDate = handover.SubmittedAt ?? handover.CreatedAt,
                            issuedDate = GetStr(w, "issueDate", handover.CreatedAt.ToString("yyyy-MM-dd")),
                            expiryOrPeriod = $"{yrs} Year(s) · Exp {GetStr(w, "expiryDate", "DLP")}",
                            authorOrIssuer = GetStr(w, "provider", "Contractor PM"),
                            subtitle = fileName,
                            fileSize = fileName,
                            downloadUrl = string.IsNullOrWhiteSpace(docUrl) ? null : docUrl
                        });
                    }
                }

                if (root.TryGetProperty("asBuiltDrawings", out var dwgEl) && dwgEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var d in dwgEl.EnumerateArray())
                    {
                        var fileName = GetStr(d, "fileName", "AsBuilt-Drawing.pdf");
                        var docUrl = GetStr(d, "documentUrl");
                        asBuiltDrawings.Add(new
                        {
                            id = GetStr(d, "id", $"asb_{Guid.NewGuid():N}"),
                            title = GetStr(d, "title", "As-Built Drawing"),
                            documentType = GetStr(d, "discipline", "As-Built"),
                            category = "drawing",
                            version = 1,
                            publicationDate = handover.SubmittedAt ?? handover.CreatedAt,
                            issuedDate = GetStr(d, "publishedDate", handover.CreatedAt.ToString("yyyy-MM-dd")),
                            expiryOrPeriod = GetStr(d, "revision", "Rev A"),
                            authorOrIssuer = "Contractor PM",
                            subtitle = $"{GetStr(d, "drawingNumber")} · {fileName}".Trim(' ', '·'),
                            fileSize = fileName,
                            downloadUrl = string.IsNullOrWhiteSpace(docUrl) ? null : docUrl
                        });
                    }
                }

                if (root.TryGetProperty("documents", out var docsEl) && docsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var docItem in docsEl.EnumerateArray())
                    {
                        var fileName = GetStr(docItem, "fileName", "Handover-Document.pdf");
                        var docUrl = GetStr(docItem, "documentUrl");
                        var cat = GetStr(docItem, "category", "Closeout Document");
                        var targetList = string.Equals(cat, "Warranty", StringComparison.OrdinalIgnoreCase)
                            ? warrantyDocs
                            : operationManuals;
                        targetList.Add(new
                        {
                            id = GetStr(docItem, "id", $"hdoc_{Guid.NewGuid():N}"),
                            title = GetStr(docItem, "title", fileName),
                            documentType = cat,
                            category = "manual",
                            version = 1,
                            publicationDate = handover.SubmittedAt ?? handover.CreatedAt,
                            issuedDate = GetStr(docItem, "uploadedAt", handover.CreatedAt.ToString("yyyy-MM-dd")),
                            expiryOrPeriod = GetStr(docItem, "notes", "Official Handover"),
                            authorOrIssuer = "Contractor PM",
                            subtitle = fileName,
                            fileSize = fileName,
                            downloadUrl = string.IsNullOrWhiteSpace(docUrl) ? null : docUrl
                        });
                    }
                }

                if (root.TryGetProperty("manualDocuments", out var manEl) && manEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var man in manEl.EnumerateArray())
                    {
                        if (man.ValueKind == JsonValueKind.String)
                        {
                            var name = man.GetString();
                            if (!string.IsNullOrWhiteSpace(name))
                            {
                                operationManuals.Add(new
                                {
                                    id = $"man_{Math.Abs(name.GetHashCode())}",
                                    title = name,
                                    documentType = "Manual / Closeout",
                                    category = "manual",
                                    version = 1,
                                    publicationDate = handover.SubmittedAt ?? handover.CreatedAt,
                                    issuedDate = handover.CreatedAt.ToString("yyyy-MM-dd"),
                                    expiryOrPeriod = "Handover File",
                                    authorOrIssuer = "Contractor PM",
                                    subtitle = name,
                                    fileSize = "Attached",
                                    downloadUrl = (string?)null
                                });
                            }
                        }
                    }
                }
            }
            catch (JsonException) { }
        }

        if (checklistItems.Count == 0)
        {
            checklistItems.AddRange(new object[]
            {
                new
                {
                    id = $"chk_cert_{handover.Id}",
                    title = "Completion Certificate",
                    description = "Formal practical completion certificate from Contractor PM",
                    isCompleted = !string.IsNullOrWhiteSpace(handover.CompletionCertificateUrl) || handover.CompletionFileAssetId is not null || operationManuals.Count > 0,
                    isRequired = true,
                    documentTitle = "Practical Completion Certificate",
                    documentSubtitle = handover.Status,
                    authorOrIssuer = "Contractor PM",
                    documentType = "Certificate"
                },
                new
                {
                    id = $"chk_warr_{handover.Id}",
                    title = "Warranty & Guarantees Pack",
                    description = "MEP, waterproofing, and structural warranties",
                    isCompleted = !string.IsNullOrWhiteSpace(handover.WarrantyDocsPackUrl) || handover.WarrantyFileAssetId is not null || warrantyDocs.Count > 0 || publishedDocs.Count > 0,
                    isRequired = true,
                    documentTitle = "Warranty Dossier",
                    documentSubtitle = "Standard 12-Month Defect Liability",
                    authorOrIssuer = "Contractor PM",
                    documentType = "Warranty"
                },
                new
                {
                    id = $"chk_keys_{handover.Id}",
                    title = "Keys & Physical Handover",
                    description = "Site access keys and final settlement status",
                    isCompleted = handover.KeysHandedOverDate is not null || handover.FinalPaymentCleared,
                    isRequired = false,
                    documentTitle = "Key Handover Schedule",
                    documentSubtitle = handover.KeysHandedOverDate?.ToString("yyyy-MM-dd") ?? "Pending date",
                    authorOrIssuer = "Contractor PM",
                    documentType = "Schedule"
                }
            });
        }

        if (warrantyDocs.Count == 0 && publishedDocs.Count > 0)
        {
            warrantyDocs.AddRange(publishedDocs.Select(d => new
            {
                id = d.Id,
                title = d.Title,
                documentType = d.Category,
                category = "warranty",
                version = d.CurrentRevision,
                publicationDate = d.UpdatedAt,
                issuedDate = d.UpdatedAt.ToString("yyyy-MM-dd"),
                expiryOrPeriod = "12 Months DLP",
                authorOrIssuer = "Contractor PM",
                subtitle = d.DocCode,
                fileSize = "Published",
                downloadUrl = d.FileUrl
            }));
        }

        var returnedEvent = events.LastOrDefault(e => e.EventType.Contains("Return", StringComparison.OrdinalIgnoreCase));

        return new
        {
            id = handover.Id,
            projectId = project.Id,
            version = handover.PackageVersion > 0 ? handover.PackageVersion : Math.Max(1, events.Count),
            status = MapHandoverStatus(handover.Status),
            rawStatus = handover.Status,
            submissionDate = handover.SubmittedAt ?? handover.CreatedAt,
            publishedAt = handover.SubmittedAt ?? handover.CreatedAt,
            acknowledgedAt = handover.AcceptedByOwnerAt,
            title = $"Digital Handover — {project.Title}",
            dossierSummary = $"Practical completion dossier for {project.Title}.",
            checklistItems,
            warrantyDocuments = warrantyDocs,
            asBuiltDrawings,
            operationManuals,
            outstandingDefects,
            returnReason = handover.ReturnReason,
            returnedAt = returnedEvent?.OccurredAt,
            ownerRating = review?.RatingOverall is int ro ? (double?)ro : null,
            punctualityRating = review?.RatingPunctuality,
            qualityRating = review?.RatingQuality,
            budgetRating = review?.RatingBudget,
            ownerReviewComment = review?.ReviewText,
            isReviewVerifiedByPlatform = review?.VerifiedByPlatform ?? false,
            isPublishedToOwner = !handover.Status.Equals("Draft", StringComparison.OrdinalIgnoreCase),
            events = events.Select((e, i) => new
            {
                id = e.Id,
                packageId = e.HandoverId,
                version = i + 1,
                eventType = MapHandoverEventType(e.EventType),
                actorRole = e.ActorUserId == ownerUserId ? "Project Owner" : "Contractor PM",
                timestamp = e.OccurredAt,
                summary = e.EventType,
                details = e.Reason
            }).ToList()
        };
    }

    private static object MapNotificationDto(Notification n) => new
    {
        id = n.Id,
        recipientId = n.RecipientUserId,
        projectId = n.ProjectId ?? string.Empty,
        title = n.Title,
        message = n.Body,
        category = n.Category,
        createdAt = n.CreatedAt,
        isRead = n.IsRead,
        readAt = n.ReadAt,
        targetRoute = n.DeepLinkRoute ?? $"/workspace/{n.ProjectId}/overview",
        targetType = n.SourceEntityType ?? "general",
        targetId = n.SourceEntityId
    };

    private static string MapHandoverStatus(string raw) => raw.Trim() switch
    {
        "Draft" => "draft",
        "Returned" or "ReturnedForRectification" => "returnedForCompletion",
        "Accepted" or "Acknowledged" => "acknowledged",
        "Completed" => "completed",
        _ => "published"
    };

    private static string MapHandoverEventType(string raw) => raw.Trim() switch
    {
        "Prepared" => "prepared",
        "Returned" or "OwnerReturned" => "returned",
        "Corrected" or "PmCorrected" => "pmCorrected",
        "RevisedPublished" => "revisedPublished",
        "Accepted" or "Acknowledged" => "acknowledged",
        "Completed" => "projectCompleted",
        _ => "published"
    };

    private static string MapRectificationEventType(string raw) => raw.Trim() switch
    {
        "IssueFlagged" => "issueFlagged",
        "FurtherIssueFlagged" => "furtherIssueFlagged",
        "CorrectionSubmitted" => "correctionSubmitted",
        "ReturnedForCorrection" => "returnedForCorrection",
        "Republished" => "republished",
        "Reinspected" => "reinspected",
        "Accepted" => "accepted",
        _ => "originalPublished"
    };

    private static string MapDefectStatus(string raw) => raw.Trim() switch
    {
        "Accepted" => "Accepted",
        "CorrectionSubmitted" or "Republished" => "Rectified",
        "ReturnedForCorrection" => "ReturnedForRework",
        _ => "Open"
    };

    private static string FormatByteSize(long bytes)
    {
        if (bytes <= 0) return "1.0 KB";
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.0} KB";
        return $"{bytes / (1024.0 * 1024.0):0.0} MB";
    }

    private static string NormalizeLocale(string? raw) => (raw ?? "en").Trim().ToLowerInvariant() switch
    {
        "si" or "sinhala" => "si",
        "ta" or "tamil" => "ta",
        _ => "en"
    };

    private static Dictionary<string, string> BuildTrilingualMap(string text) => new()
    {
        ["en"] = text,
        ["si"] = $"[සිංහල පරිවර්තනය] {text}",
        ["ta"] = $"[தமிழ் மொழிபெயர்ப்பு] {text}"
    };
}
