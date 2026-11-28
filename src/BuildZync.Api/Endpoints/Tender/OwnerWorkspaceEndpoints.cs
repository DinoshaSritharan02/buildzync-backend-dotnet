using BuildZync.Application.Identity;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Procurement;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Api.Endpoints.Tender;

public sealed record OwnerTaskDecisionInput(int Version, string? IssueNote = null, string? IssueTitle = null);
public sealed record OwnerMilestoneDecisionInput(string? Reason = null);
public sealed record OwnerPaymentRecordInput(string ClaimId, string PaymentRef, string PaymentMethod, string BankName, long AmountPaidMinorUnits, string PaymentDate, string? Notes = null);
public sealed record OwnerVariationDecisionInput(bool Approved, string? Reason = null);
public sealed record OwnerSelectDecisionInput(string SelectedOptionId, string? ChoiceNote = null);
public sealed record OwnerSendChatInput(string BodyText, string? ThreadId = null);

/// <summary>
/// PostgreSQL-backed authenticated Project Owner active workspace endpoints
/// serving milestones, published tasks/photos, quality acceptance, claims/payments,
/// variations, decisions, published documents, chat, notifications, and digital handover.
/// </summary>
public static class OwnerWorkspaceEndpoints
{
    public static IEndpointRouteBuilder MapOwnerWorkspaceEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // GET /v1/owner/projects is registered in M2CoreEndpoints to avoid route ambiguity and support both ?status=DRAFT and active project summaries.
        app.MapGet("/v1/owner/projects", ListOwnerProjects);
        app.MapGet("/v1/owner/projects/{projectId}/workspace", GetOwnerWorkspaceSnapshot);

        app.MapPost("/v1/owner/projects/{projectId}/tasks/{taskId}/accept", AcceptPublishedTask);
        app.MapPost("/v1/owner/projects/{projectId}/tasks/{taskId}/flag-issue", FlagPublishedTaskIssue);
        app.MapPost("/v1/owner/projects/{projectId}/milestones/{milestoneId}/accept-quality", AcceptMilestoneQuality);
        app.MapPost("/v1/owner/projects/{projectId}/milestones/{milestoneId}/reject-quality", RejectMilestoneQuality);

        app.MapPost("/v1/owner/projects/{projectId}/claims/{claimId}/approve", ApproveOwnerClaim);
        app.MapPost("/v1/owner/projects/{projectId}/payments", RecordExternalPayment);
        app.MapPost("/v1/owner/projects/{projectId}/variations/{variationId}/decide", DecideVariation);
        app.MapPost("/v1/owner/projects/{projectId}/decisions/{decisionId}/select", SelectOwnerDecisionOption);
        app.MapPost("/v1/owner/projects/{projectId}/chat/messages", SendOwnerChatMessage);
        app.MapPost("/v1/owner/projects/{projectId}/handover/acknowledge", AcknowledgeHandover);

        return app;
    }

    private static async Task<(ActorContext? Actor, IResult? Error)> ResolveOwnerAsync(HttpContext http, CancellationToken ct)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, ct);
        if (!resolved.Authenticated || resolved.Actor is null) return (null, Results.Unauthorized());
        if (resolved.Actor.Role != ActorRole.Owner) return (null, Results.Forbid());
        return (resolved.Actor, null);
    }

    internal static async Task<IResult> BuildOwnerProjectsResultAsync(
        ActorContext actor,
        BuildZyncDbContext db,
        string? statusFilter,
        CancellationToken ct)
    {
    private static async Task<IResult> ListOwnerProjects(HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, error) = await ResolveOwnerAsync(http, ct);
        if (error is not null || actor is null) return error!;

        var projects = await db.Projects.AsNoTracking()
            .Where(p => p.OwnerUserId == actor.UserId)
            .OrderByDescending(p => p.UpdatedAt)
            .ToListAsync(ct);

        if (!string.IsNullOrWhiteSpace(statusFilter))
        {
            projects = projects
                .Where(p => string.Equals(p.Status, statusFilter.Trim(), StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        var orgIds = projects.Where(p => p.AwardedContractorOrgId is not null).Select(p => p.AwardedContractorOrgId!).Distinct().ToArray();
        var orgs = await db.Organisations.AsNoTracking().Where(o => orgIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, ct);
        var projIds = projects.Select(p => p.Id).ToArray();
        var tasks = await db.Set<ProjectTask>().AsNoTracking().Where(t => projIds.Contains(t.ProjectId) && t.PublishedToOwner).ToListAsync(ct);
        var claims = await db.Set<MilestoneClaim>().AsNoTracking().Where(c => projIds.Contains(c.ProjectId)).ToListAsync(ct);

        var items = projects.Select(p =>
        {
            Organisation? org = p.AwardedContractorOrgId is not null && orgs.TryGetValue(p.AwardedContractorOrgId, out var o) ? o : null;
            var pubTasks = tasks.Where(t => t.ProjectId == p.Id).ToList();
            var claimed = claims.Where(c => c.ProjectId == p.Id).Sum(c => c.TotalClaimedMinorUnits);
            var reported = pubTasks.Count > 0 ? pubTasks.Average(t => (double)t.CompletionPct) : (p.Status == "COMPLETED" ? 100.0 : 0.0);
            var accepted = pubTasks.Count > 0 ? pubTasks.Count(t => t.OwnerAccepted) * 100.0 / pubTasks.Count : (p.Status == "COMPLETED" ? 100.0 : 0.0);

            return new
            {
                id = p.Id,
                projectCode = p.ProjectCode,
                title = p.Title,
                district = p.District,
                siteLocation = p.Location,
                projectType = p.ProjectType,
                status = p.Status,
                contractorName = org?.TradingName ?? "Awaiting Award",
                contractorGrade = org?.CidaGrade ?? "Pending",
                contractAmountMinorUnits = p.ApprovedContractMinorUnits,
                claimedAmountMinorUnits = claimed,
                paidAmountMinorUnits = p.TotalPaidMinorUnits,
                reportedProgress = Math.Round(reported, 1),
                acceptedProgress = Math.Round(accepted, 1),
                startDate = (p.StartDate ?? DateOnly.FromDateTime(p.CreatedAt.UtcDateTime)).ToString("yyyy-MM-dd"),
                targetCompletionDate = (p.ExpectedCompletionDate ?? DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(8))).ToString("yyyy-MM-dd")
            };
        }).ToArray();

        return Results.Ok(new { items });
    }

    private static async Task<IResult> GetOwnerWorkspaceSnapshot(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, error) = await ResolveOwnerAsync(http, ct);
        if (error is not null || actor is null) return error!;

        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId && p.OwnerUserId == actor.UserId, ct);
        if (project is null) return Results.NotFound();

        var org = project.AwardedContractorOrgId is not null
            ? await db.Organisations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == project.AwardedContractorOrgId, ct)
            : null;
        var milestones = await db.Set<Milestone>().AsNoTracking().Where(m => m.ProjectId == projectId).OrderBy(m => m.SequenceOrder).ToListAsync(ct);
        // Hard privacy rule: Owner only sees tasks published to Owner.
        var publishedTasks = await db.Set<ProjectTask>().AsNoTracking()
            .Where(t => t.ProjectId == projectId && t.PublishedToOwner)
            .OrderBy(t => t.TaskCode)
            .ToListAsync(ct);
        var claims = await db.Set<MilestoneClaim>().AsNoTracking().Where(c => c.ProjectId == projectId).OrderByDescending(c => c.CreatedAt).ToListAsync(ct);
        var payments = await db.Set<ExternalPaymentRecord>().AsNoTracking().Where(p => p.ProjectId == projectId).OrderByDescending(p => p.CreatedAt).ToListAsync(ct);
        var variations = await db.Set<VariationRequest>().AsNoTracking().Where(v => v.ProjectId == projectId).OrderByDescending(v => v.CreatedAt).ToListAsync(ct);
        var documents = await db.Set<ProjectDocument>().AsNoTracking().Where(d => d.ProjectId == projectId && d.OwnerPublicationStatus != "Draft").ToListAsync(ct);
        var decisions = await db.Set<OwnerDecisionItem>().AsNoTracking().Where(d => d.ProjectId == projectId).ToListAsync(ct);
        var decisionIds = decisions.Select(d => d.Id).ToArray();
        var options = await db.Set<DecisionOption>().AsNoTracking().Where(o => decisionIds.Contains(o.DecisionItemId)).ToListAsync(ct);
        var threads = await db.Set<ProjectChatThread>().AsNoTracking().Where(t => t.ProjectId == projectId).ToListAsync(ct);
        var messages = await db.Set<ProjectChatMessage>().AsNoTracking().Where(m => m.ProjectId == projectId).OrderBy(m => m.SentAt).ToListAsync(ct);
        var handover = await db.Set<DigitalHandover>().AsNoTracking().FirstOrDefaultAsync(h => h.ProjectId == projectId, ct);
        var notifications = await db.Set<Notification>().AsNoTracking().Where(n => n.RecipientUserId == actor.UserId && n.ProjectId == projectId).OrderByDescending(n => n.CreatedAt).ToListAsync(ct);

        var reported = publishedTasks.Count > 0 ? publishedTasks.Average(t => (double)t.CompletionPct) : (project.Status == "COMPLETED" ? 100.0 : 0.0);
        var accepted = publishedTasks.Count > 0 ? publishedTasks.Count(t => t.OwnerAccepted) * 100.0 / publishedTasks.Count : (project.Status == "COMPLETED" ? 100.0 : 0.0);

        return Results.Ok(new
        {
            project = new
            {
                id = project.Id,
                title = project.Title,
                siteLocation = project.Location,
                contractorName = org?.TradingName ?? "Awaiting Award",
                contractorGrade = org?.CidaGrade ?? "Verified",
                status = project.Status,
                contractAmountMinorUnits = project.ApprovedContractMinorUnits,
                claimedAmountMinorUnits = claims.Sum(c => c.TotalClaimedMinorUnits),
                paidAmountMinorUnits = payments.Where(p => p.PmVerificationStatus == "Verified").Sum(p => p.ReceivedAmountMinorUnits ?? p.AmountPaidMinorUnits),
                reportedProgress = Math.Round(reported, 1),
                acceptedProgress = Math.Round(accepted, 1),
                startDate = (project.StartDate ?? DateOnly.FromDateTime(project.CreatedAt.UtcDateTime)).ToString("O"),
                targetCompletionDate = (project.ExpectedCompletionDate ?? DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(8))).ToString("O")
            },
            milestones = milestones.Select(m => new
            {
                id = m.Id,
                title = m.Title,
                order = m.SequenceOrder,
                status = m.Status,
                plannedAmountMinorUnits = m.PlannedAmountMinorUnits,
                targetDate = m.TargetDate.ToString("O"),
                tasks = publishedTasks.Where(t => t.MilestoneId == m.Id).Select(t => new
                {
                    id = t.Id,
                    milestoneId = t.MilestoneId,
                    title = t.Title,
                    description = t.Description ?? string.Empty,
                    status = t.OwnerAccepted ? "Accepted" : "Published",
                    completionPct = t.CompletionPct,
                    ownerAccepted = t.OwnerAccepted,
                    ownerIssueStatus = t.OwnerIssueStatus,
                    ownerIssueNote = t.OwnerIssueNote,
                    evidencePhotosJson = t.EvidencePhotos,
                    version = (int)t.RowVersion
                }).ToArray()
            }).ToArray(),
            claims,
            payments,
            variations,
            documents,
            decisions = decisions.Select(d => new { decision = d, options = options.Where(o => o.DecisionItemId == d.Id).ToArray() }).ToArray(),
            chatThreads = threads,
            chatMessages = messages,
            handover,
            notifications
        });
    }

    private static async Task<IResult> AcceptPublishedTask(string projectId, string taskId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, error) = await ResolveOwnerAsync(http, ct);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.OwnerUserId == actor.UserId, ct)) return Results.NotFound();

        var task = await db.Set<ProjectTask>().FirstOrDefaultAsync(t => t.Id == taskId && t.ProjectId == projectId && t.PublishedToOwner, ct);
        if (task is null) return Results.NotFound();

        task.OwnerAccepted = true;
        task.OwnerAcceptedAt = DateTimeOffset.UtcNow;
        task.OwnerIssueStatus = "None";
        task.Status = "Accepted";
        task.RowVersion += 1;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { id = task.Id, ownerAccepted = task.OwnerAccepted, version = task.RowVersion });
    }

    private static async Task<IResult> FlagPublishedTaskIssue(string projectId, string taskId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, error) = await ResolveOwnerAsync(http, ct);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.OwnerUserId == actor.UserId, ct)) return Results.NotFound();

        var input = await http.Request.ReadFromJsonAsync<OwnerTaskDecisionInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.IssueNote)) return Results.BadRequest();

        var task = await db.Set<ProjectTask>().FirstOrDefaultAsync(t => t.Id == taskId && t.ProjectId == projectId && t.PublishedToOwner, ct);
        if (task is null) return Results.NotFound();

        task.OwnerAccepted = false;
        task.OwnerIssueStatus = "Flagged";
        task.OwnerIssueNote = input.IssueNote.Trim();
        task.OwnerIssueFlaggedAt = DateTimeOffset.UtcNow;
        task.RowVersion += 1;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { id = task.Id, ownerIssueStatus = task.OwnerIssueStatus, version = task.RowVersion });
    }

    private static async Task<IResult> AcceptMilestoneQuality(string projectId, string milestoneId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, error) = await ResolveOwnerAsync(http, ct);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.OwnerUserId == actor.UserId, ct)) return Results.NotFound();

        var ms = await db.Set<Milestone>().FirstOrDefaultAsync(m => m.Id == milestoneId && m.ProjectId == projectId, ct);
        if (ms is null) return Results.NotFound();

        ms.Status = "Accepted";
        ms.ApprovedByOwnerAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { id = ms.Id, status = ms.Status });
    }

    private static async Task<IResult> RejectMilestoneQuality(string projectId, string milestoneId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, error) = await ResolveOwnerAsync(http, ct);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.OwnerUserId == actor.UserId, ct)) return Results.NotFound();

        var ms = await db.Set<Milestone>().FirstOrDefaultAsync(m => m.Id == milestoneId && m.ProjectId == projectId, ct);
        if (ms is null) return Results.NotFound();

        ms.Status = "CorrectionRequired";
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { id = ms.Id, status = ms.Status });
    }

    private static async Task<IResult> ApproveOwnerClaim(string projectId, string claimId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, error) = await ResolveOwnerAsync(http, ct);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.OwnerUserId == actor.UserId, ct)) return Results.NotFound();

        var claim = await db.Set<MilestoneClaim>().FirstOrDefaultAsync(c => c.Id == claimId && c.ProjectId == projectId, ct);
        if (claim is null) return Results.NotFound();

        claim.Status = "Approved";
        claim.ApprovedAt = DateTimeOffset.UtcNow;
        claim.ApprovedByOwnerUserId = actor.UserId;
        await db.SaveChangesAsync(ct);
        return Results.Ok(claim);
    }

    private static async Task<IResult> RecordExternalPayment(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, error) = await ResolveOwnerAsync(http, ct);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.OwnerUserId == actor.UserId, ct)) return Results.NotFound();

        var input = await http.Request.ReadFromJsonAsync<OwnerPaymentRecordInput>(ct);
        if (input is null || input.AmountPaidMinorUnits <= 0 || string.IsNullOrWhiteSpace(input.ClaimId)) return Results.BadRequest();

        var rec = new ExternalPaymentRecord
        {
            Id = "pay_" + Guid.NewGuid().ToString("N")[..14],
            ClaimId = input.ClaimId,
            ProjectId = projectId,
            PaymentRef = input.PaymentRef,
            PaymentMethod = input.PaymentMethod,
            BankName = input.BankName,
            AmountPaidMinorUnits = input.AmountPaidMinorUnits,
            PaymentDate = DateOnly.TryParse(input.PaymentDate, out var d) ? d : DateOnly.FromDateTime(DateTime.UtcNow),
            PmVerificationStatus = "Pending",
            Notes = input.Notes,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Set<ExternalPaymentRecord>().Add(rec);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/v1/owner/projects/{projectId}/payments/{rec.Id}", rec);
    }

    private static async Task<IResult> DecideVariation(string projectId, string variationId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, error) = await ResolveOwnerAsync(http, ct);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.OwnerUserId == actor.UserId, ct)) return Results.NotFound();

        var input = await http.Request.ReadFromJsonAsync<OwnerVariationDecisionInput>(ct);
        var variation = await db.Set<VariationRequest>().FirstOrDefaultAsync(v => v.Id == variationId && v.ProjectId == projectId, ct);
        if (variation is null || input is null) return Results.NotFound();

        variation.OwnerApprovalStatus = input.Approved ? "Approved" : "Rejected";
        variation.Status = input.Approved ? "Approved" : "Rejected";
        variation.ApprovedAt = input.Approved ? DateTimeOffset.UtcNow : null;
        variation.RejectionReason = input.Approved ? null : input.Reason;
        await db.SaveChangesAsync(ct);
        return Results.Ok(variation);
    }

    private static async Task<IResult> SelectOwnerDecisionOption(string projectId, string decisionId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, error) = await ResolveOwnerAsync(http, ct);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.OwnerUserId == actor.UserId, ct)) return Results.NotFound();

        var input = await http.Request.ReadFromJsonAsync<OwnerSelectDecisionInput>(ct);
        var decision = await db.Set<OwnerDecisionItem>().FirstOrDefaultAsync(d => d.Id == decisionId && d.ProjectId == projectId, ct);
        if (decision is null || input is null) return Results.NotFound();

        decision.SelectedOptionId = input.SelectedOptionId;
        decision.OwnerChoiceNote = input.ChoiceNote;
        decision.Status = "Selected";
        decision.DecisionMadeAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return Results.Ok(decision);
    }

    private static async Task<IResult> SendOwnerChatMessage(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, error) = await ResolveOwnerAsync(http, ct);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.OwnerUserId == actor.UserId, ct)) return Results.NotFound();

        var input = await http.Request.ReadFromJsonAsync<OwnerSendChatInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.BodyText)) return Results.BadRequest();

        var threadId = input.ThreadId ?? await db.Set<ProjectChatThread>().Where(t => t.ProjectId == projectId).Select(t => t.Id).FirstOrDefaultAsync(ct);
        if (threadId is null)
        {
            var thr = new ProjectChatThread { Id = "thr_" + Guid.NewGuid().ToString("N")[..12], ProjectId = projectId, ThreadKind = "ProjectGeneral", Visibility = "OwnerAndPm", CreatedByUserId = actor.UserId, CreatedAt = DateTimeOffset.UtcNow };
            db.Set<ProjectChatThread>().Add(thr);
            threadId = thr.Id;
        }

        var msg = new ProjectChatMessage
        {
            Id = "msg_" + Guid.NewGuid().ToString("N")[..14],
            ThreadId = threadId,
            ProjectId = projectId,
            SenderUserId = actor.UserId,
            BodyText = input.BodyText.Trim(),
            SourceLocale = "en",
            SentAt = DateTimeOffset.UtcNow
        };
        db.Set<ProjectChatMessage>().Add(msg);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/v1/owner/projects/{projectId}/chat/{msg.Id}", msg);
    }

    private static async Task<IResult> AcknowledgeHandover(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, error) = await ResolveOwnerAsync(http, ct);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.OwnerUserId == actor.UserId, ct)) return Results.NotFound();

        var handover = await db.Set<DigitalHandover>().FirstOrDefaultAsync(h => h.ProjectId == projectId, ct);
        if (handover is null) return Results.NotFound();

        handover.Status = "Accepted";
        handover.AcknowledgedByOwnerUserId = actor.UserId;
        handover.AcceptedByOwnerAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return Results.Ok(handover);
    }
}
