using System.Text.Json;
using BuildZync.Api.Endpoints.Shared;
using BuildZync.Application.Identity;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Procurement;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Shared;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Api.Endpoints.Tender;

public sealed record OwnerTaskDecisionInput(int Version, string? IssueNote = null, string? IssueTitle = null);
public sealed record OwnerMilestoneDecisionInput(string? Reason = null);
public sealed record OwnerPaymentRecordInput(string ClaimId, string? PaymentRef = null, string PaymentMethod = "BankTransfer", string BankName = "Commercial Bank", long AmountPaidMinorUnits = 0L, string PaymentDate = "", string? Notes = null, string? SlipImageUrl = null, string? SlipFileAssetId = null, string? ReceiptFileName = null, string? ReceiptMimeType = null);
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

        // GET /v1/owner/projects is registered in TenderCoreEndpoints to avoid route ambiguity and support both ?status=DRAFT and active project summaries.
        var owner = app.MapGroup("")
            .WithTags("Owner - Workspace");

        owner.MapGet("/v1/owner/project-invites", ListOwnerProjectInvites);
        owner.MapPost("/v1/owner/project-invites/{inviteId}/accept", AcceptOwnerProjectInvite);
        owner.MapPost("/v1/owner/project-invites/claim", ClaimOwnerProjectByCode);
        owner.MapPost("/v1/owner/project-invites/{inviteId}/decline", DeclineOwnerProjectInvite);
        owner.MapGet("/v1/owner/projects/{projectId}/workspace", GetOwnerWorkspaceSnapshot);

        owner.MapPost("/v1/owner/projects/{projectId}/tasks/{taskId}/accept", AcceptPublishedTask);
        owner.MapPost("/v1/owner/projects/{projectId}/tasks/{taskId}/flag-issue", FlagPublishedTaskIssue);
        owner.MapPost("/v1/owner/projects/{projectId}/milestones/{milestoneId}/accept-quality", AcceptMilestoneQuality);
        owner.MapPost("/v1/owner/projects/{projectId}/milestones/{milestoneId}/reject-quality", RejectMilestoneQuality);

        owner.MapPost("/v1/owner/projects/{projectId}/claims/{claimId}/approve", ApproveOwnerClaim);
        owner.MapPost("/v1/owner/projects/{projectId}/payments", RecordExternalPayment);
        owner.MapPost("/v1/owner/projects/{projectId}/variations/{variationId}/decide", DecideVariation);
        owner.MapPost("/v1/owner/projects/{projectId}/decisions/{decisionId}/select", SelectOwnerDecisionOption);
        owner.MapPost("/v1/owner/projects/{projectId}/chat/messages", SendOwnerChatMessage);
        owner.MapPost("/v1/owner/projects/{projectId}/handover/acknowledge", AcknowledgeHandover);

        return app;
    }

    private static async Task<(ActorContext? Actor, IResult? Error)> ResolveOwnerAsync(HttpContext http, CancellationToken ct)
    {
        var resolved = await TenderSessionActor.ResolveAsync(http, ct);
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
        var milestones = projIds.Length == 0 ? new List<Milestone>() : await db.Set<Milestone>().AsNoTracking().Where(m => projIds.Contains(m.ProjectId)).ToListAsync(ct);
        var allTasks = projIds.Length == 0 ? new List<ProjectTask>() : await db.Set<ProjectTask>().AsNoTracking().Where(t => projIds.Contains(t.ProjectId)).ToListAsync(ct);
        var claims = await db.Set<MilestoneClaim>().AsNoTracking().Where(c => projIds.Contains(c.ProjectId) && c.Status != "Draft").ToListAsync(ct);
        var verifiedPayments = await db.Set<ExternalPaymentRecord>().AsNoTracking()
            .Where(p => projIds.Contains(p.ProjectId) && p.PmVerificationStatus == "Verified")
            .ToListAsync(ct);

        var items = projects.Select(p =>
        {
            Organisation? org = p.AwardedContractorOrgId is not null && orgs.TryGetValue(p.AwardedContractorOrgId, out var o) ? o : null;
            var pMilestones = milestones.Where(m => m.ProjectId == p.Id).ToList();
            var pTasks = allTasks.Where(t => t.ProjectId == p.Id).ToList();
            var progress = ProjectProgressCalculator.Compute(p.Status, pMilestones, pTasks, ownerPublishedOnly: true);
            var claimed = claims.Where(c => c.ProjectId == p.Id).Sum(c => c.TotalClaimedMinorUnits);
            var verifiedPaid = verifiedPayments
                .Where(pay => pay.ProjectId == p.Id)
                .Sum(pay => pay.ReceivedAmountMinorUnits ?? pay.AmountPaidMinorUnits);
            var paidMinorUnits = Math.Max(p.TotalPaidMinorUnits, verifiedPaid);

            return new
            {
                id = p.Id,
                projectCode = p.ProjectCode,
                title = p.Title,
                district = p.District,
                siteLocation = p.Location,
                projectType = p.ProjectType,
                status = string.IsNullOrWhiteSpace(p.Status) ? "DRAFT" : p.Status.Trim().ToUpperInvariant(),
                contractorName = org?.TradingName ?? "Awaiting Award",
                contractorGrade = org?.CidaGrade ?? "Pending",
                contractAmountMinorUnits = p.ApprovedContractMinorUnits,
                claimedAmountMinorUnits = claimed,
                paidAmountMinorUnits = paidMinorUnits,
                reportedProgress = progress.ReportedProgress,
                acceptedProgress = progress.AcceptedProgress,
                reportedProgressFraction = progress.ReportedFraction,
                acceptedProgressFraction = progress.AcceptedFraction,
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
        var allProjectTasks = await db.Set<ProjectTask>().AsNoTracking()
            .Where(t => t.ProjectId == projectId)
            .OrderBy(t => t.TaskCode)
            .ToListAsync(ct);
        // Hard privacy rule: Owner only sees tasks published to Owner.
        var publishedTasks = allProjectTasks.Where(t => t.PublishedToOwner).ToList();
        // Hard privacy rules: Owner never sees PM draft claims/variations or InternalTeam (PM<->Supervisor) chat threads.
        var claims = await db.Set<MilestoneClaim>().AsNoTracking()
            .Where(c => c.ProjectId == projectId && c.Status != "Draft")
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync(ct);
        var payments = await db.Set<ExternalPaymentRecord>().AsNoTracking().Where(p => p.ProjectId == projectId).OrderByDescending(p => p.CreatedAt).ToListAsync(ct);
        var expenses = await db.Set<ContractorExpense>().AsNoTracking()
            .Where(e => e.ProjectId == projectId)
            .ToListAsync(ct);
        var variations = await db.Set<VariationRequest>().AsNoTracking()
            .Where(v => v.ProjectId == projectId && v.Status != "Draft")
            .OrderByDescending(v => v.CreatedAt)
            .ToListAsync(ct);
        var rawDocuments = await db.Set<ProjectDocument>().AsNoTracking().Where(d => d.ProjectId == projectId && d.OwnerPublicationStatus != "Draft").ToListAsync(ct);
        var docIds = rawDocuments.Select(d => d.Id).ToArray();
        var latestRevs = docIds.Length == 0
            ? new Dictionary<string, DocumentRevision>()
            : (await db.Set<DocumentRevision>().AsNoTracking()
                .Where(r => r.ProjectId == projectId && docIds.Contains(r.DocumentId) && r.PublicationState == "Published")
                .OrderByDescending(r => r.CreatedAt)
                .ToListAsync(ct))
                .GroupBy(r => r.DocumentId)
                .ToDictionary(g => g.Key, g => g.First());
        var docAssetIds = latestRevs.Values.Select(r => r.FileAssetId).Distinct().ToArray();
        var docAssets = docAssetIds.Length == 0
            ? new Dictionary<string, FileAsset>()
            : await db.Set<FileAsset>().AsNoTracking()
                .Where(a => docAssetIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, ct);
        var documents = rawDocuments.Select(d =>
        {
            latestRevs.TryGetValue(d.Id, out var latestRev);
            var asset = latestRev is not null && docAssets.TryGetValue(latestRev.FileAssetId, out var a) ? a : null;
            var mime = asset?.MimeType ?? "application/pdf";
            var sizeBytes = asset?.SizeBytes ?? 0;
            var fileType = mime.Contains("pdf", StringComparison.OrdinalIgnoreCase)
                ? "PDF"
                : mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                    ? "IMAGE"
                    : mime.Contains("word", StringComparison.OrdinalIgnoreCase) || (asset?.ObjectKey.EndsWith(".docx", StringComparison.OrdinalIgnoreCase) ?? false)
                        ? "DOCX"
                        : mime;
            var fileSize = sizeBytes >= 1024 * 1024
                ? $"{sizeBytes / (1024.0 * 1024.0):F1} MB"
                : sizeBytes >= 1024
                    ? $"{Math.Max(1, sizeBytes / 1024)} KB"
                    : sizeBytes > 0
                        ? $"{sizeBytes} B"
                        : "1.0 MB";
            return new
            {
                id = d.Id,
                projectId = d.ProjectId,
                category = d.Category,
                title = d.Title,
                docCode = d.DocCode,
                currentRevision = d.CurrentRevision,
                fileUrl = d.FileUrl,
                status = d.Status,
                uploadedByUserId = d.UploadedByUserId,
                requiresOwnerAcknowledgement = d.RequiresOwnerAcknowledgement,
                acknowledgedByOwnerAt = d.AcknowledgedByOwnerAt,
                createdAt = d.CreatedAt,
                updatedAt = d.UpdatedAt,
                ownerPublicationStatus = d.OwnerPublicationStatus,
                mimeType = mime,
                fileType,
                sizeBytes,
                fileSize
            };
        }).ToArray();
        var decisions = await db.Set<OwnerDecisionItem>().AsNoTracking().Where(d => d.ProjectId == projectId).ToListAsync(ct);
        var decisionIds = decisions.Select(d => d.Id).ToArray();
        var options = await db.Set<DecisionOption>().AsNoTracking().Where(o => decisionIds.Contains(o.DecisionItemId)).ToListAsync(ct);
        var threads = await db.Set<ProjectChatThread>().AsNoTracking()
            .Where(t => t.ProjectId == projectId && t.Visibility != "InternalTeam")
            .ToListAsync(ct);
        var visibleThreadIds = threads.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        var rawMessages = await db.Set<ProjectChatMessage>().AsNoTracking()
            .Where(m => m.ProjectId == projectId)
            .OrderBy(m => m.SentAt)
            .ToListAsync(ct);
        var visibleMessages = rawMessages.Where(m => visibleThreadIds.Contains(m.ThreadId)).ToList();
        var senderIds = visibleMessages.Select(m => m.SenderUserId).Distinct().ToArray();
        var senderLookup = senderIds.Length == 0
            ? new Dictionary<string, string>()
            : await db.Users.AsNoTracking()
                .Where(u => senderIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var messages = visibleMessages.Select(m =>
        {
            var isOwner = string.Equals(m.SenderUserId, project.OwnerUserId, StringComparison.Ordinal);
            return new
            {
                id = m.Id,
                threadId = m.ThreadId,
                projectId = m.ProjectId,
                senderUserId = m.SenderUserId,
                senderRole = isOwner ? "Owner" : "ContractorPM",
                senderName = isOwner ? "You" : senderLookup.GetValueOrDefault(m.SenderUserId, "Contractor PM"),
                bodyText = m.BodyText,
                sourceLocale = m.SourceLocale,
                sentAt = m.SentAt
            };
        }).ToArray();
        var handover = await db.Set<DigitalHandover>().AsNoTracking().FirstOrDefaultAsync(h => h.ProjectId == projectId, ct);
        var notifications = await db.Set<Notification>().AsNoTracking().Where(n => n.RecipientUserId == actor.UserId && n.ProjectId == projectId).OrderByDescending(n => n.CreatedAt).ToListAsync(ct);

        var assigneeIds = allProjectTasks.Where(t => !string.IsNullOrWhiteSpace(t.AssignedToUserId)).Select(t => t.AssignedToUserId!).Distinct().ToArray();
        var assignees = assigneeIds.Length == 0
            ? new Dictionary<string, string>()
            : await db.Users.AsNoTracking().Where(u => assigneeIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        var agreed = await db.Set<Agreement>().AsNoTracking()
            .Where(a => a.ProjectId == projectId && a.Status != "Cancelled" && a.Status != "Superseded")
            .OrderByDescending(a => a.AgreementVersion)
            .FirstOrDefaultAsync(ct);
        var retentionPct = agreed?.RetentionPct ?? RetentionPolicyCalculator.DefaultRetentionPct;
        var dlpMonths = agreed?.DefectLiabilityMonths ?? RetentionPolicyCalculator.DefaultDefectLiabilityMonths;
        var retentionSummary = RetentionPolicyCalculator.SummarizeProject(retentionPct, dlpMonths, claims, handover?.AcceptedByOwnerAt);
        var progress = ProjectProgressCalculator.Compute(project.Status, milestones, allProjectTasks, ownerPublishedOnly: true);
        var totalMilestonesCount = milestones.Count;
        var completedMilestonesCount = milestones.Count(m =>
        {
            if (ExecutionStatusNormalizer.IsProjectClosed(project.Status)) return true;
            if (progress.ByMilestone.TryGetValue(m.Id, out var mp) && mp.TotalTaskCount > 0)
                return mp.AcceptedTaskCount == mp.TotalTaskCount;
            return string.Equals(m.Status, "Accepted", StringComparison.OrdinalIgnoreCase)
                || string.Equals(m.Status, "Completed", StringComparison.OrdinalIgnoreCase)
                || string.Equals(m.Status, "CompletedAccepted", StringComparison.OrdinalIgnoreCase);
        });
        var allMilestonesAccepted = totalMilestonesCount > 0 && completedMilestonesCount == totalMilestonesCount;

        var slipAssetIds = payments.Where(p => !string.IsNullOrWhiteSpace(p.SlipFileAssetId)).Select(p => p.SlipFileAssetId!).Distinct().ToArray();
        var slipAssets = slipAssetIds.Length == 0
            ? new Dictionary<string, FileAsset>()
            : await db.Set<FileAsset>().AsNoTracking().Where(a => slipAssetIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        var claimLookup = claims.ToDictionary(c => c.Id);
        var reqsByDecision = await db.Set<MaterialRequest>().AsNoTracking()
            .Where(r => r.ProjectId == projectId && r.LinkedDecisionId != null)
            .ToListAsync(ct);

        var serializedPayments = payments.Select(p =>
        {
            var asset = !string.IsNullOrWhiteSpace(p.SlipFileAssetId) && slipAssets.TryGetValue(p.SlipFileAssetId, out var sa) ? sa : null;
            claimLookup.TryGetValue(p.ClaimId, out var c);
            var claimTitle = c is null
                ? $"Claim {p.ClaimId}"
                : (c.MilestoneId is not null
                    ? (milestones.FirstOrDefault(m => m.Id == c.MilestoneId)?.Title ?? c.ClaimNumber)
                    : (string.Equals(c.ClaimType, "MaterialAdvance", StringComparison.OrdinalIgnoreCase)
                        ? $"Material Full Payment · {c.ClaimNumber}"
                        : c.ClaimNumber));
            var receiptFileName = asset is not null
                ? asset.ObjectKey.Split('/').LastOrDefault()
                : (!string.IsNullOrWhiteSpace(p.SlipImageUrl) && !p.SlipImageUrl.StartsWith("/") && !p.SlipImageUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? p.SlipImageUrl
                    : null);
            return new
            {
                id = p.Id,
                claimId = p.ClaimId,
                claimTitle,
                claimType = c?.ClaimType ?? "MilestoneProgress",
                projectId = p.ProjectId,
                paymentRef = p.PaymentRef,
                paymentMethod = p.PaymentMethod,
                bankName = p.BankName,
                amountPaidMinorUnits = p.AmountPaidMinorUnits,
                paymentDate = p.PaymentDate.ToString("yyyy-MM-dd"),
                slipImageUrl = p.SlipImageUrl,
                slipFileAssetId = p.SlipFileAssetId,
                receiptFileName,
                receiptMimeType = asset?.MimeType,
                pmVerificationStatus = p.PmVerificationStatus,
                verifiedByPmUserId = p.VerifiedByPmUserId,
                verifiedAt = p.VerifiedAt,
                notes = p.Notes,
                createdAt = p.CreatedAt,
                receivedAmountMinorUnits = p.ReceivedAmountMinorUnits,
                reconciledAt = p.ReconciledAt,
                officialReceiptNumber = string.Equals(p.PmVerificationStatus, "Verified", StringComparison.OrdinalIgnoreCase)
                    ? $"REC-{p.PaymentRef}"
                    : null,
                rowVersion = p.RowVersion
            };
        }).ToArray();

        return Results.Ok(new
        {
            project = new
            {
                id = project.Id,
                ownerUserId = project.OwnerUserId,
                title = project.Title,
                siteLocation = project.Location,
                contractorName = org?.TradingName ?? "Awaiting Award",
                contractorGrade = org?.CidaGrade ?? "Verified",
                status = string.IsNullOrWhiteSpace(project.Status) ? "ACTIVE" : project.Status.Trim().ToUpperInvariant(),
                baselineBudgetMinorUnits = project.BaselineBudgetMinorUnits ?? project.ApprovedContractMinorUnits,
                contractAmountMinorUnits = project.ApprovedContractMinorUnits,
                claimedAmountMinorUnits = claims.Sum(c => c.TotalClaimedMinorUnits),
                paidAmountMinorUnits = payments.Where(p => p.PmVerificationStatus == "Verified").Sum(p => p.ReceivedAmountMinorUnits ?? p.AmountPaidMinorUnits),
                retentionPct = retentionSummary.RetentionPct,
                defectLiabilityMonths = retentionSummary.DefectLiabilityMonths,
                retentionHeldMinorUnits = retentionSummary.TotalRetentionHeldMinorUnits,
                retentionReleasedMinorUnits = retentionSummary.TotalRetentionReleasedMinorUnits,
                retentionOutstandingMinorUnits = retentionSummary.RetentionOutstandingMinorUnits,
                dlpReleaseEligibleAt = retentionSummary.DlpReleaseEligibleAt?.ToString("O"),
                reportedProgress = progress.ReportedProgress,
                acceptedProgress = progress.AcceptedProgress,
                reportedProgressFraction = progress.ReportedFraction,
                acceptedProgressFraction = progress.AcceptedFraction,
                totalMilestonesCount,
                completedMilestonesCount,
                allMilestonesAccepted,
                startDate = (project.StartDate ?? DateOnly.FromDateTime(project.CreatedAt.UtcDateTime)).ToString("O"),
                targetCompletionDate = (project.ExpectedCompletionDate ?? DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(8))).ToString("O")
            },
            milestones = milestones.Select(m =>
            {
                progress.ByMilestone.TryGetValue(m.Id, out var msProg);
                var msClaims = claims.Where(c => string.Equals(c.MilestoneId, m.Id, StringComparison.Ordinal)).ToList();
                var acceptedMsClaims = msClaims
                    .Where(c => c.Status is "Approved" or "PaidSent" or "PaidAcknowledged" or "PartiallyPaid")
                    .ToList();
                var pendingMsClaims = msClaims
                    .Where(c => c.Status is "Submitted" or "ClarificationRequested")
                    .ToList();
                var approvedMsVars = variations
                    .Where(v => string.Equals(v.RelatedMilestoneId, m.Id, StringComparison.Ordinal)
                                && (v.AppliedToContract || string.Equals(v.Status, "Approved", StringComparison.OrdinalIgnoreCase)))
                    .ToList();
                var msExpenses = expenses
                    .Where(e => string.Equals(e.MilestoneId, m.Id, StringComparison.Ordinal))
                    .ToList();

                var acceptedLabourBase = acceptedMsClaims
                    .Where(c => string.Equals(c.ClaimType, "LabourDraw", StringComparison.OrdinalIgnoreCase))
                    .Sum(c => c.BaseAmountMinorUnits);
                var settledLaborMinor = msExpenses
                    .Where(e => string.Equals(e.Category, "Labor", StringComparison.OrdinalIgnoreCase))
                    .Sum(e => e.AmountMinorUnits);
                var baseSalaryMinorUnits = Math.Max(
                    acceptedLabourBase,
                    m.PlannedAmountMinorUnits > 0 ? Math.Min(settledLaborMinor, m.PlannedAmountMinorUnits) : settledLaborMinor);

                var acceptedMaterialBase = acceptedMsClaims
                    .Where(c => string.Equals(c.ClaimType, "MaterialAdvance", StringComparison.OrdinalIgnoreCase))
                    .Sum(c => c.BaseAmountMinorUnits);
                var settledMaterialMinor = msExpenses
                    .Where(e => string.Equals(e.Category, "Materials", StringComparison.OrdinalIgnoreCase)
                                || string.Equals(e.Category, "VendorInvoice", StringComparison.OrdinalIgnoreCase))
                    .Sum(e => e.AmountMinorUnits);
                var baseMaterialMinorUnits = Math.Max(
                    acceptedMaterialBase,
                    m.PlannedAmountMinorUnits > 0 ? Math.Min(settledMaterialMinor, m.PlannedAmountMinorUnits) : settledMaterialMinor);

                var extraSalaryMinorUnits = acceptedMsClaims
                    .Where(c => string.Equals(c.ClaimType, "LabourDraw", StringComparison.OrdinalIgnoreCase))
                    .Sum(c => c.VariationAmountMinorUnits + c.UnforeseenAmountMinorUnits);
                var extraMaterialMinorUnits = acceptedMsClaims
                    .Where(c => string.Equals(c.ClaimType, "MaterialAdvance", StringComparison.OrdinalIgnoreCase))
                    .Sum(c => c.VariationAmountMinorUnits + c.UnforeseenAmountMinorUnits);
                var nonCatAcceptedClaims = acceptedMsClaims
                    .Where(c => !string.Equals(c.ClaimType, "LabourDraw", StringComparison.OrdinalIgnoreCase)
                                && !string.Equals(c.ClaimType, "MaterialAdvance", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                var extraVariationMinorUnits = Math.Max(
                    approvedMsVars.Sum(v => v.CostImpactMinorUnits),
                    nonCatAcceptedClaims.Sum(c => c.VariationAmountMinorUnits));
                var extraUnforeseenMinorUnits = nonCatAcceptedClaims.Sum(c => c.UnforeseenAmountMinorUnits);
                var totalExtraMinorUnits = extraVariationMinorUnits + extraUnforeseenMinorUnits + extraSalaryMinorUnits + extraMaterialMinorUnits;
                var acceptedClaimsTotalMinorUnits = acceptedMsClaims.Sum(c => c.TotalClaimedMinorUnits);
                var acceptedClaimsBaseMinorUnits = acceptedMsClaims.Sum(c => c.BaseAmountMinorUnits);
                var pendingExtraMinorUnits = pendingMsClaims.Sum(c => c.VariationAmountMinorUnits + c.UnforeseenAmountMinorUnits);

                var msAllTasks = allProjectTasks.Where(t => t.MilestoneId == m.Id).ToList();
                var pendingPmTasksCount = msAllTasks.Count(t => !t.PublishedToOwner && (t.SupervisorSignedOff || t.CompletionPct >= 100));
                var inProgressTasksCount = msAllTasks.Count(t => !t.PublishedToOwner && !t.SupervisorSignedOff && t.CompletionPct < 100 && (t.CompletionPct > 0 || string.Equals(t.Status, "InProgress", StringComparison.OrdinalIgnoreCase)));
                var pendingTasksCount = msAllTasks.Count(t => !t.PublishedToOwner && !t.SupervisorSignedOff && t.CompletionPct == 0 && !string.Equals(t.Status, "InProgress", StringComparison.OrdinalIgnoreCase));
                var acceptedTasksCount = msProg?.AcceptedTaskCount ?? 0;
                var publishedTasksCount = msProg?.PublishedTaskCount ?? 0;
                var totalTasksCount = msProg?.TotalTaskCount ?? msAllTasks.Count;
                var effectiveStatus = ExecutionStatusNormalizer.IsProjectClosed(project.Status)
                    ? "Accepted"
                    : (totalTasksCount > 0 && acceptedTasksCount == totalTasksCount)
                        ? "Accepted"
                        : (publishedTasksCount > acceptedTasksCount)
                            ? "Reported"
                            : string.Equals(m.Status, "Blocked", StringComparison.OrdinalIgnoreCase)
                                ? "Blocked"
                                : (pendingPmTasksCount > 0 || inProgressTasksCount > 0 || (msProg?.ReportedProgress ?? 0) > 0)
                                    ? "InProgress"
                                    : (totalTasksCount > 0 ? "Pending" : m.Status);

                return new
                {
                    id = m.Id,
                    title = m.Title,
                    order = m.SequenceOrder,
                    status = effectiveStatus,
                    plannedAmountMinorUnits = m.PlannedAmountMinorUnits,
                    financeBreakdown = new
                    {
                        plannedBaseMinorUnits = m.PlannedAmountMinorUnits,
                        baseSalaryMinorUnits,
                        baseMaterialMinorUnits,
                        acceptedClaimsBaseMinorUnits,
                        extraVariationMinorUnits,
                        extraUnforeseenMinorUnits,
                        extraSalaryMinorUnits,
                        extraMaterialMinorUnits,
                        totalExtraMinorUnits,
                        acceptedClaimsTotalMinorUnits,
                        pendingExtraMinorUnits
                    },
                    reportedProgress = msProg?.ReportedProgress ?? 0.0,
                    acceptedProgress = msProg?.AcceptedProgress ?? 0.0,
                    reportedProgressFraction = msProg?.ReportedFraction ?? 0.0,
                    acceptedProgressFraction = msProg?.AcceptedFraction ?? 0.0,
                    totalTasksCount,
                    acceptedTasksCount,
                    publishedTasksCount,
                    pendingPmTasksCount,
                    inProgressTasksCount,
                    pendingTasksCount,
                    targetDate = m.TargetDate.ToString("O"),
                    acceptedDate = m.ApprovedByOwnerAt?.ToString("O"),
                    aiCheck = (object?)null,
                    wbsTasks = msAllTasks.Select(t =>
                    {
                        var realStatus = t.OwnerAccepted
                            ? "Accepted"
                            : t.PublishedToOwner
                                ? (t.OwnerIssueStatus == "Flagged"
                                    ? "FlaggedIssue"
                                    : t.OwnerIssueStatus == "Rectified"
                                        ? "ReinspectionRequired"
                                        : "Published")
                                : (t.SupervisorSignedOff || t.CompletionPct >= 100)
                                    ? "PendingPMVerification"
                                    : (t.CompletionPct > 0 || string.Equals(t.Status, "InProgress", StringComparison.OrdinalIgnoreCase))
                                        ? "InProgress"
                                        : "Pending";
                        return new
                        {
                            id = t.Id,
                            milestoneId = t.MilestoneId,
                            title = t.Title,
                            status = realStatus,
                            completionPct = t.PublishedToOwner ? t.CompletionPct : (t.OwnerAccepted ? 100 : (t.SupervisorSignedOff ? 100 : t.CompletionPct)),
                            assigneeName = t.AssignedToUserId is not null && assignees.TryGetValue(t.AssignedToUserId, out var an) ? an : "Site Supervisor",
                            publishedToOwner = t.PublishedToOwner,
                            ownerAccepted = t.OwnerAccepted,
                            ownerIssueStatus = t.OwnerIssueStatus,
                            photoCount = t.PublishedToOwner
                                ? BuildZync.Api.Endpoints.Shared.TaskEvidenceCodec.PartitionEvidence(t.EvidencePhotos).Photos.Count()
                                : 0
                        };
                    }).ToArray(),
                    tasks = publishedTasks.Where(t => t.MilestoneId == m.Id).Select(t => new
                    {
                        id = t.Id,
                        milestoneId = t.MilestoneId,
                        title = t.Title,
                        description = t.Description ?? string.Empty,
                        status = t.OwnerAccepted
                            ? "Accepted"
                            : t.OwnerIssueStatus == "Flagged"
                                ? "FlaggedIssue"
                                : t.OwnerIssueStatus == "Rectified"
                                    ? "ReinspectionRequired"
                                    : "Published",
                        completionPct = t.CompletionPct,
                        assigneeName = t.AssignedToUserId is not null && assignees.TryGetValue(t.AssignedToUserId, out var an) ? an : "Site Supervisor",
                        isCompletedOnSite = t.SupervisorSignedOff || t.CompletionPct >= 100 || t.PublishedToOwner,
                        publishedToOwner = t.PublishedToOwner,
                        ownerAccepted = t.OwnerAccepted,
                        ownerAcceptedAt = t.OwnerAcceptedAt?.ToString("O"),
                        ownerIssueStatus = t.OwnerIssueStatus,
                        ownerIssueNote = t.OwnerIssueStatus == "Flagged" ? t.OwnerIssueNote : null,
                        completionNote = t.OwnerIssueStatus == "None" ? t.OwnerIssueNote : null,
                        completedAt = (t.SupervisorSignedOffAt ?? t.PublishedAt ?? t.UpdatedAt).ToString("O"),
                        isRectificationTask = t.TaskCode.StartsWith("RCT-", StringComparison.OrdinalIgnoreCase),
                        evidencePhotosJson = JsonSerializer.Serialize(
                            BuildZync.Api.Endpoints.Shared.TaskEvidenceCodec.PartitionEvidence(t.EvidencePhotos).Photos),
                        evidenceDocuments = BuildZync.Api.Endpoints.Shared.TaskEvidenceCodec.PartitionEvidence(t.EvidencePhotos).Documents,
                        version = (int)t.RowVersion
                    }).ToArray()
                };
            }).ToArray(),
            claims = claims.Select(c =>
            {
                var brk = RetentionPolicyCalculator.ComputeClaimBreakdown(c.ClaimType, c.TotalClaimedMinorUnits, retentionPct);
                var milestoneTitle = c.MilestoneId is not null
                    ? milestones.FirstOrDefault(m => m.Id == c.MilestoneId)?.Title
                    : null;
                milestoneTitle ??= string.Equals(c.ClaimType, "MaterialAdvance", StringComparison.OrdinalIgnoreCase)
                    ? "Material Full Payment"
                    : "Project Work Stage";
                return new
                {
                    id = c.Id,
                    projectId = c.ProjectId,
                    milestoneId = c.MilestoneId,
                    milestoneTitle,
                    claimNumber = c.ClaimNumber,
                    claimType = c.ClaimType,
                    baseAmountMinorUnits = c.BaseAmountMinorUnits,
                    variationAmountMinorUnits = c.VariationAmountMinorUnits,
                    unforeseenAmountMinorUnits = c.UnforeseenAmountMinorUnits,
                    totalClaimedMinorUnits = c.TotalClaimedMinorUnits,
                    grossClaimedMinorUnits = brk.GrossAmountMinorUnits,
                    retentionPct = brk.RetentionPct,
                    retentionHoldbackMinorUnits = brk.RetentionHoldbackMinorUnits,
                    netPayableMinorUnits = brk.NetPayableMinorUnits,
                    status = c.Status,
                    submittedAt = c.SubmittedAt,
                    approvedAt = c.ApprovedAt,
                    rejectionReason = c.RejectionReason,
                    createdAt = c.CreatedAt,
                    sourceReferenceId = c.SourceReferenceId,
                    approvedByOwnerUserId = c.ApprovedByOwnerUserId,
                    rowVersion = c.RowVersion
                };
            }).ToArray(),
            payments = serializedPayments,
            variations = variations.Select(v => new
            {
                id = v.Id,
                projectId = v.ProjectId,
                relatedMilestoneId = v.RelatedMilestoneId,
                relatedMilestoneTitle = v.RelatedMilestoneId is not null
                    ? milestones.FirstOrDefault(m => m.Id == v.RelatedMilestoneId)?.Title
                    : null,
                requestCode = v.RequestCode,
                title = v.Title,
                description = v.Description,
                costImpactMinorUnits = v.CostImpactMinorUnits,
                timeImpactDays = v.TimeImpactDays,
                initiatorRole = v.InitiatorRole,
                initiatorUserId = v.InitiatorUserId,
                status = v.Status,
                ownerApprovalStatus = v.OwnerApprovalStatus,
                contractorApprovalStatus = v.ContractorApprovalStatus,
                appliedToContract = v.AppliedToContract,
                approvedAt = v.ApprovedAt,
                decidedByOwnerUserId = v.DecidedByOwnerUserId,
                rejectionReason = v.RejectionReason,
                proposalVersion = v.ProposalVersion,
                createdAt = v.CreatedAt,
                rowVersion = v.RowVersion
            }).ToArray(),
            documents,
            decisions = decisions.Select(d =>
            {
                var linkedReq = reqsByDecision.FirstOrDefault(r => r.LinkedDecisionId == d.Id);
                var linkedClaim = linkedReq?.LinkedClaimId is not null && claimLookup.TryGetValue(linkedReq.LinkedClaimId, out var lc)
                    ? lc
                    : claims.FirstOrDefault(c => c.SourceReferenceId == d.Id || (linkedReq != null && c.SourceReferenceId == linkedReq.Id));
                return new
                {
                    decision = d,
                    options = options.Where(o => o.DecisionItemId == d.Id).ToArray(),
                    linkedClaimId = linkedClaim?.Id,
                    linkedClaimStatus = linkedClaim?.Status,
                    linkedClaimAmountMinorUnits = linkedClaim is not null
                        ? RetentionPolicyCalculator.ComputeClaimBreakdown(linkedClaim.ClaimType, linkedClaim.TotalClaimedMinorUnits, retentionPct).NetPayableMinorUnits
                        : (long?)null
                };
            }).ToArray(),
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
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId && p.OwnerUserId == actor.UserId, ct);
        if (project is null) return Results.NotFound();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var task = await db.Set<ProjectTask>().FirstOrDefaultAsync(t => t.Id == taskId && t.ProjectId == projectId && t.PublishedToOwner, ct);
        if (task is null) return Results.NotFound();
        if (task.OwnerIssueStatus == "Flagged")
        {
            return Results.Conflict(new { error = "Resolve flagged quality defect before accepting this task." });
        }
        if (task.CompletionPct < 100 && !task.SupervisorSignedOff)
        {
            return Results.Conflict(new { error = "Task must reach 100% completion with site sign-off before Owner acceptance." });
        }

        var now = DateTimeOffset.UtcNow;
        task.OwnerAccepted = true;
        task.OwnerAcceptedAt = now;
        task.OwnerIssueStatus = "None";
        task.Status = "Accepted";
        task.UpdatedAt = now;
        task.RowVersion += 1;

        db.Set<TaskDefectEvent>().Add(new TaskDefectEvent
        {
            Id = "tde_" + Guid.NewGuid().ToString("N")[..14],
            TaskId = task.Id,
            ProjectId = projectId,
            RoundNo = (int)task.RowVersion,
            EventType = "Accepted",
            ActorUserId = actor.UserId,
            IssueNote = "Site verification photos approved and task accepted by Project Owner.",
            CreatedAt = now
        });

        await SyncMilestoneStatusFromTasksAsync(db, projectId, task.MilestoneId, now, ct);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { id = task.Id, ownerAccepted = task.OwnerAccepted, version = task.RowVersion });
    }

    private static async Task<IResult> FlagPublishedTaskIssue(string projectId, string taskId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, error) = await ResolveOwnerAsync(http, ct);
        if (error is not null || actor is null) return error!;
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId && p.OwnerUserId == actor.UserId, ct);
        if (project is null) return Results.NotFound();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var input = await http.Request.ReadFromJsonAsync<OwnerTaskDecisionInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.IssueNote)) return Results.BadRequest();

        var task = await db.Set<ProjectTask>().FirstOrDefaultAsync(t => t.Id == taskId && t.ProjectId == projectId && t.PublishedToOwner, ct);
        if (task is null) return Results.NotFound();
        if (task.OwnerIssueStatus == "Flagged")
        {
            return Results.Conflict(new { error = "Resolve flagged quality defect before accepting this task." });
        }
        if (task.CompletionPct < 100 && !task.SupervisorSignedOff)
        {
            return Results.Conflict(new { error = "Task must reach 100% completion with site sign-off before Owner acceptance." });
        }

        var now = DateTimeOffset.UtcNow;
        var cleanNote = input.IssueNote.Trim();
        task.OwnerAccepted = false;
        task.OwnerIssueStatus = "Flagged";
        task.Status = "FlaggedIssue";
        task.OwnerIssueNote = cleanNote;
        task.OwnerIssueFlaggedAt = now;
        task.UpdatedAt = now;
        task.RowVersion += 1;

        db.Set<TaskDefectEvent>().Add(new TaskDefectEvent
        {
            Id = "tde_" + Guid.NewGuid().ToString("N")[..14],
            TaskId = task.Id,
            ProjectId = projectId,
            RoundNo = (int)task.RowVersion,
            EventType = "OwnerFlaggedIssue",
            ActorUserId = actor.UserId,
            IssueNote = cleanNote,
            CreatedAt = now
        });

        await SyncMilestoneStatusFromTasksAsync(db, projectId, task.MilestoneId, now, ct);

        if (!string.IsNullOrWhiteSpace(project.AwardedContractorOrgId))
        {
            var pmUserId = await db.Organisations.AsNoTracking()
                .Where(o => o.Id == project.AwardedContractorOrgId)
                .Select(o => o.OwnerPmUserId)
                .FirstOrDefaultAsync(ct);
            if (!string.IsNullOrWhiteSpace(pmUserId))
            {
                db.Set<Notification>().Add(new Notification
                {
                    Id = "ntf_" + Guid.NewGuid().ToString("N")[..14],
                    RecipientUserId = pmUserId,
                    ProjectId = projectId,
                    Category = "Quality",
                    Title = $"Owner Flagged Defect: {task.Title}",
                    Body = cleanNote,
                    SourceEntityId = task.Id,
                    DeepLinkRoute = $"/contractor/projects/{projectId}?tab=wbs",
                    IsRead = false,
                    CreatedAt = now
                });
            }
        }

        await db.SaveChangesAsync(ct);
        return Results.Ok(new { id = task.Id, ownerIssueStatus = task.OwnerIssueStatus, version = task.RowVersion });
    }

    private static async Task<IResult> AcceptMilestoneQuality(string projectId, string milestoneId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, error) = await ResolveOwnerAsync(http, ct);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.OwnerUserId == actor.UserId, ct)) return Results.NotFound();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var ms = await db.Set<Milestone>().FirstOrDefaultAsync(m => m.Id == milestoneId && m.ProjectId == projectId, ct);
        if (ms is null) return Results.NotFound();

        var msTasks = await db.Set<ProjectTask>().AsNoTracking()
            .Where(t => t.ProjectId == projectId && t.MilestoneId == milestoneId)
            .ToListAsync(ct);
        if (msTasks.Count == 0 || msTasks.Any(t => !t.PublishedToOwner || !t.OwnerAccepted || t.OwnerIssueStatus == "Flagged"))
        {
            return Results.Conflict(new { error = "All tasks in this milestone must be published, inspected, and accepted before formal milestone sign-off." });
        }

        ms.Status = "Accepted";
        ms.ApprovedByOwnerAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { id = ms.Id, status = ms.Status });
    }

    internal static async Task SyncMilestoneStatusFromTasksAsync(
        BuildZyncDbContext db,
        string projectId,
        string? milestoneId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(milestoneId))
            return;

        var ms = await db.Set<Milestone>().FirstOrDefaultAsync(m => m.Id == milestoneId && m.ProjectId == projectId, ct);
        if (ms is null)
            return;

        var msTasks = await db.Set<ProjectTask>()
            .Where(t => t.ProjectId == projectId && t.MilestoneId == milestoneId)
            .ToListAsync(ct);
        if (msTasks.Count == 0)
            return;

        if (msTasks.All(t => t.OwnerAccepted && t.OwnerIssueStatus != "Flagged" && t.OwnerIssueStatus != "Open"))
        {
            ms.Status = "Accepted";
            ms.ApprovedByOwnerAt ??= now;
        }
        else if (!string.Equals(ms.Status, "Blocked", StringComparison.OrdinalIgnoreCase))
        {
            ms.ApprovedByOwnerAt = null;
            if (msTasks.Any(t => t.PublishedToOwner && !t.OwnerAccepted))
            {
                ms.Status = "Reported";
            }
            else if (msTasks.Any(t => t.CompletionPct > 0 || t.SupervisorSignedOff || string.Equals(t.Status, "InProgress", StringComparison.OrdinalIgnoreCase)))
            {
                ms.Status = "InProgress";
            }
            else
            {
                ms.Status = "Pending";
            }
        }
    }

    private static async Task<IResult> RejectMilestoneQuality(string projectId, string milestoneId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, error) = await ResolveOwnerAsync(http, ct);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.OwnerUserId == actor.UserId, ct)) return Results.NotFound();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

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
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var claim = await db.Set<MilestoneClaim>().FirstOrDefaultAsync(c => c.Id == claimId && c.ProjectId == projectId, ct);
        if (claim is null) return Results.NotFound();
        if (claim.Status is not ("Submitted" or "OwnerReview" or "ClarificationRequested"))
        {
            return Results.Conflict(new { error = $"Claim in status '{claim.Status}' cannot be approved." });
        }

        claim.Status = "Approved";
        claim.ApprovedAt = DateTimeOffset.UtcNow;
        claim.ApprovedByOwnerUserId = actor.UserId;
        claim.RowVersion += 1;
        await db.SaveChangesAsync(ct);
        return Results.Ok(claim);
    }

    private static async Task<IResult> RecordExternalPayment(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, error) = await ResolveOwnerAsync(http, ct);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.OwnerUserId == actor.UserId, ct)) return Results.NotFound();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var input = await http.Request.ReadFromJsonAsync<OwnerPaymentRecordInput>(ct);
        var hasSlip = !string.IsNullOrWhiteSpace(input?.SlipFileAssetId) || !string.IsNullOrWhiteSpace(input?.SlipImageUrl);
        if (input is null || input.AmountPaidMinorUnits <= 0 || string.IsNullOrWhiteSpace(input.ClaimId) || (string.IsNullOrWhiteSpace(input.PaymentRef) && !hasSlip))
            return Results.BadRequest(new { error = "claimId, positive amountPaidMinorUnits, and either a payment reference or receipt file are required." });

        var claim = await db.Set<MilestoneClaim>().FirstOrDefaultAsync(c => c.Id == input.ClaimId && c.ProjectId == projectId, ct);
        if (claim is null) return Results.NotFound(new { error = "Target claim not found on this project." });
        if (claim.Status is "Draft" or "Submitted" or "Rejected" or "PaidAcknowledged")
        {
            return Results.Conflict(new { error = $"Cannot record payment for claim in '{claim.Status}' status." });
        }

        var trimmedRef = string.IsNullOrWhiteSpace(input.PaymentRef)
            ? $"SLIP-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}"
            : input.PaymentRef.Trim();
        var duplicateRef = await db.Set<ExternalPaymentRecord>().AsNoTracking()
            .AnyAsync(p => p.ClaimId == claim.Id && p.PaymentRef == trimmedRef, ct);
        if (duplicateRef)
        {
            return Results.Conflict(new { error = $"Duplicate payment reference '{trimmedRef}' for this claim." });
        }

        var agreed = await db.Set<Agreement>().AsNoTracking()
            .Where(a => a.ProjectId == projectId && a.Status != "Cancelled" && a.Status != "Superseded")
            .OrderByDescending(a => a.AgreementVersion)
            .FirstOrDefaultAsync(ct);
        var retentionPct = agreed?.RetentionPct ?? RetentionPolicyCalculator.DefaultRetentionPct;
        var brk = RetentionPolicyCalculator.ComputeClaimBreakdown(claim.ClaimType, claim.TotalClaimedMinorUnits, retentionPct);

        var existingPayments = await db.Set<ExternalPaymentRecord>().AsNoTracking()
            .Where(p => p.ClaimId == claim.Id && p.PmVerificationStatus != "Disputed")
            .ToListAsync(ct);
        var alreadyCommitted = existingPayments.Sum(p =>
            p.PmVerificationStatus == "Verified"
                ? (p.ReceivedAmountMinorUnits ?? p.AmountPaidMinorUnits)
                : p.AmountPaidMinorUnits);
        if (alreadyCommitted + input.AmountPaidMinorUnits > brk.NetPayableMinorUnits)
        {
            var remainingMinor = Math.Max(0L, brk.NetPayableMinorUnits - alreadyCommitted);
            return Results.BadRequest(new
            {
                error = $"Payment LKR {input.AmountPaidMinorUnits / 100m:N2} exceeds remaining net payable LKR {remainingMinor / 100m:N2} (after {brk.RetentionPct:N1}% retention holdback)."
            });
        }

        var slipUrl = string.IsNullOrWhiteSpace(input.SlipImageUrl) ? null : input.SlipImageUrl.Trim();
        if (slipUrl is not null && (slipUrl.StartsWith("file://", StringComparison.OrdinalIgnoreCase) || slipUrl.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)))
        {
            return Results.BadRequest(new { error = "Unsupported payment slip URL scheme." });
        }

        string? validatedSlipAssetId = null;
        if (!string.IsNullOrWhiteSpace(input.SlipFileAssetId))
        {
            var slipAsset = await db.Set<FileAsset>().AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == input.SlipFileAssetId.Trim() && a.UploadedByUserId == actor.UserId, ct);
            if (slipAsset is not null)
            {
                validatedSlipAssetId = slipAsset.Id;
                slipUrl ??= $"/v1/files/{Uri.EscapeDataString(slipAsset.Id)}/download-url";
            }
        }

        var rec = new ExternalPaymentRecord
        {
            Id = "pay_" + Guid.NewGuid().ToString("N")[..14],
            ClaimId = input.ClaimId,
            ProjectId = projectId,
            PaymentRef = trimmedRef,
            PaymentMethod = string.IsNullOrWhiteSpace(input.PaymentMethod) ? "BankTransfer" : input.PaymentMethod.Trim(),
            BankName = string.IsNullOrWhiteSpace(input.BankName) ? "Bank Transfer" : input.BankName.Trim(),
            AmountPaidMinorUnits = input.AmountPaidMinorUnits,
            PaymentDate = DateOnly.TryParse(input.PaymentDate, out var d) ? d : DateOnly.FromDateTime(DateTime.UtcNow),
            SlipImageUrl = slipUrl,
            SlipFileAssetId = validatedSlipAssetId,
            PmVerificationStatus = "Pending",
            Notes = string.IsNullOrWhiteSpace(input.Notes) ? input.ReceiptFileName?.Trim() : input.Notes.Trim(),
            CreatedAt = DateTimeOffset.UtcNow
        };
        if (claim.Status != "PartiallyPaid")
        {
            claim.Status = "PaidSent";
        }
        claim.RowVersion += 1;
        db.Set<ExternalPaymentRecord>().Add(rec);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/v1/owner/projects/{projectId}/payments/{rec.Id}", rec);
    }

    private static async Task<IResult> DecideVariation(string projectId, string variationId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, error) = await ResolveOwnerAsync(http, ct);
        if (error is not null || actor is null) return error!;
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId && p.OwnerUserId == actor.UserId, ct);
        if (project is null) return Results.NotFound();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct, allowDuringHandover: false) is { } blocked) return blocked;

        var input = await http.Request.ReadFromJsonAsync<OwnerVariationDecisionInput>(ct);
        var variation = await db.Set<VariationRequest>().FirstOrDefaultAsync(v => v.Id == variationId && v.ProjectId == projectId, ct);
        if (variation is null || input is null) return Results.NotFound();

        if (variation.AppliedToContract || variation.Status is "Approved" or "Rejected" or "Cancelled" or "Withdrawn")
        {
            return Results.Conflict(new { error = $"Variation '{variation.RequestCode}' has already been finalized ({variation.Status})." });
        }

        if (string.Equals(variation.Status, "Draft", StringComparison.OrdinalIgnoreCase))
        {
            return Results.Conflict(new { error = "Contractor PM must submit this draft variation before Owner decision." });
        }

        if (!input.Approved && string.IsNullOrWhiteSpace(input.Reason))
        {
            return Results.BadRequest(new { error = "Rejection reason is required when declining a variation order." });
        }

        var now = DateTimeOffset.UtcNow;
        variation.OwnerApprovalStatus = input.Approved ? "Approved" : "Rejected";
        variation.Status = input.Approved ? "Approved" : "Rejected";
        variation.ApprovedAt = input.Approved ? now : null;
        variation.RejectionReason = input.Approved ? null : input.Reason?.Trim();
        variation.DecidedByOwnerUserId = actor.UserId;
        variation.RowVersion += 1;

        if (input.Approved)
        {
            project.ApprovedContractMinorUnits = Math.Max(0L, project.ApprovedContractMinorUnits + variation.CostImpactMinorUnits);
            if (variation.TimeImpactDays != 0)
            {
                var currentTarget = project.ExpectedCompletionDate ?? DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(Math.Max(1, project.RequestedHandoverMonths)));
                project.ExpectedCompletionDate = currentTarget.AddDays(variation.TimeImpactDays);
            }
            variation.AppliedToContract = true;
            variation.ContractorApprovalStatus = "PendingPmConfirm";
            project.UpdatedAt = now;
        }

        await db.SaveChangesAsync(ct);
        return Results.Ok(variation);
    }

    private static async Task<IResult> SelectOwnerDecisionOption(string projectId, string decisionId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, error) = await ResolveOwnerAsync(http, ct);
        if (error is not null || actor is null) return error!;
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId && p.OwnerUserId == actor.UserId, ct);
        if (project is null) return Results.NotFound();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var input = await http.Request.ReadFromJsonAsync<OwnerSelectDecisionInput>(ct);
        var decision = await db.Set<OwnerDecisionItem>().FirstOrDefaultAsync(d => d.Id == decisionId && d.ProjectId == projectId, ct);
        if (decision is null || input is null) return Results.NotFound();
        if (decision.Status is "Confirmed" or "Rejected")
        {
            return Results.Conflict(new { error = $"Decision '{decision.DecisionCode}' is already finalized ({decision.Status})." });
        }

        var option = await db.Set<DecisionOption>().AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == input.SelectedOptionId && o.DecisionItemId == decision.Id, ct);
        if (option is null)
        {
            return Results.BadRequest(new { error = "Selected finish option does not belong to this decision item." });
        }

        var allDecisionOptions = await db.Set<DecisionOption>()
            .Where(o => o.DecisionItemId == decision.Id)
            .ToListAsync(ct);
        foreach (var opt in allDecisionOptions)
        {
            opt.IsSelected = opt.Id == option.Id;
        }

        var now = DateTimeOffset.UtcNow;
        decision.SelectedOptionId = option.Id;
        decision.OwnerChoiceNote = input.ChoiceNote?.Trim();
        decision.CostImpactMinorUnits = option.UnitCostImpactMinorUnits;
        decision.Status = "Selected";
        decision.DecisionMadeAt = now;
        decision.RowVersion += 1;

        var linkedReqs = await db.Set<MaterialRequest>()
            .Where(r => r.ProjectId == projectId && r.LinkedDecisionId == decision.Id)
            .ToListAsync(ct);
        foreach (var mr in linkedReqs)
        {
            mr.SelectionStatus = "OwnerConfirmed";
            mr.SelectedOptionName = string.IsNullOrWhiteSpace(option.Brand)
                ? option.OptionName
                : $"{option.Brand} · {option.OptionName}";
        }
        VariationRequest? linkedVariation = null;
        if (option.UnitCostImpactMinorUnits != 0L)
        {
            var marker = $"[FinishDecision:{decision.Id}]";
            var existingLinked = await db.Set<VariationRequest>()
                .FirstOrDefaultAsync(v => v.ProjectId == projectId && v.Description.Contains(marker), ct);
            if (existingLinked is not null)
            {
                if (existingLinked.AppliedToContract)
                {
                    project.ApprovedContractMinorUnits = Math.Max(0L, project.ApprovedContractMinorUnits - existingLinked.CostImpactMinorUnits);
                }
                existingLinked.Title = $"Finish Upgrade: {decision.Title} ({option.OptionName})";
                existingLinked.Description = $"{marker} Owner selected {option.OptionName} ({option.Brand}) with cost delta LKR {option.UnitCostImpactMinorUnits / 100m:N2}.";
                existingLinked.CostImpactMinorUnits = option.UnitCostImpactMinorUnits;
                existingLinked.DecidedByOwnerUserId = actor.UserId;
                existingLinked.ApprovedAt = now;
                existingLinked.AppliedToContract = true;
                existingLinked.RowVersion += 1;
                project.ApprovedContractMinorUnits = Math.Max(0L, project.ApprovedContractMinorUnits + option.UnitCostImpactMinorUnits);
                project.UpdatedAt = now;
                linkedVariation = existingLinked;
            }
            else
            {
                var seq = await db.Set<VariationRequest>().CountAsync(v => v.ProjectId == projectId, ct) + 1;
                var shortProj = projectId.Length >= 4 ? projectId[^4..].ToUpperInvariant() : "PROJ";
                var reqCode = $"VAR-DEC-{shortProj}-{seq:000}";
                while (await db.Set<VariationRequest>().AnyAsync(v => v.ProjectId == projectId && v.RequestCode == reqCode, ct))
                {
                    seq++;
                    reqCode = $"VAR-DEC-{shortProj}-{seq:000}";
                }

                linkedVariation = new VariationRequest
                {
                    Id = "var_" + Guid.NewGuid().ToString("N")[..14],
                    ProjectId = projectId,
                    RelatedMilestoneId = decision.MilestoneId,
                    RequestCode = reqCode,
                    Title = $"Finish Upgrade: {decision.Title} ({option.OptionName})",
                    Description = $"{marker} Owner selected {option.OptionName} ({option.Brand}) with cost delta LKR {option.UnitCostImpactMinorUnits / 100m:N2}.",
                    CostImpactMinorUnits = option.UnitCostImpactMinorUnits,
                    TimeImpactDays = 0,
                    InitiatorRole = "Owner",
                    InitiatorUserId = actor.UserId,
                    Status = "Approved",
                    OwnerApprovalStatus = "Approved",
                    ContractorApprovalStatus = "PendingPmConfirm",
                    DecidedByOwnerUserId = actor.UserId,
                    ApprovedAt = now,
                    AppliedToContract = true,
                    CreatedAt = now,
                    RowVersion = 1L
                };
                db.Set<VariationRequest>().Add(linkedVariation);
                project.ApprovedContractMinorUnits = Math.Max(0L, project.ApprovedContractMinorUnits + option.UnitCostImpactMinorUnits);
                project.UpdatedAt = now;
            }
        }

        await db.SaveChangesAsync(ct);
        return Results.Ok(new { decision, linkedVariationId = linkedVariation?.Id });
    }

    private static async Task<IResult> SendOwnerChatMessage(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, error) = await ResolveOwnerAsync(http, ct);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.OwnerUserId == actor.UserId, ct)) return Results.NotFound();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var input = await http.Request.ReadFromJsonAsync<OwnerSendChatInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.BodyText)) return Results.BadRequest();

        string? threadId = null;
        if (!string.IsNullOrWhiteSpace(input.ThreadId))
        {
            threadId = await db.Set<ProjectChatThread>()
                .Where(t => t.Id == input.ThreadId && t.ProjectId == projectId && t.Visibility != "InternalTeam")
                .Select(t => t.Id)
                .FirstOrDefaultAsync(ct);
        }
        threadId ??= await db.Set<ProjectChatThread>()
            .Where(t => t.ProjectId == projectId && t.Visibility == "OwnerAndPm")
            .Select(t => t.Id)
            .FirstOrDefaultAsync(ct);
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
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId && p.OwnerUserId == actor.UserId, ct);
        if (project is null) return Results.NotFound();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct, allowDuringHandover: true) is { } blocked) return blocked;

        var handover = await db.Set<DigitalHandover>().FirstOrDefaultAsync(h => h.ProjectId == projectId, ct);
        if (handover is null) return Results.NotFound();

        if (handover.Status.Equals("Accepted", StringComparison.OrdinalIgnoreCase)
            || handover.Status.Equals("Completed", StringComparison.OrdinalIgnoreCase)
            || handover.IsFinalLocked)
        {
            return Results.Conflict(new { errorCode = "HND_ALREADY_ACCEPTED", title = "Handover already accepted", status = 409 });
        }

        if (!handover.Status.Equals("Submitted", StringComparison.OrdinalIgnoreCase)
            && !handover.Status.Equals("Published", StringComparison.OrdinalIgnoreCase)
            && !handover.Status.Equals("ReadyForReview", StringComparison.OrdinalIgnoreCase))
        {
            return Results.Conflict(new
            {
                errorCode = "HND_NOT_PUBLISHED",
                title = "Handover not published for Owner acceptance",
                detail = $"Handover package must be Submitted before acceptance (current status: '{handover.Status}').",
                status = 409
            });
        }

        var milestones = await db.Set<Milestone>().AsNoTracking()
            .Where(m => m.ProjectId == projectId)
            .Select(m => m.Status)
            .ToListAsync(ct);
        if (milestones.Count == 0 || milestones.Any(s =>
                !s.Equals("Accepted", StringComparison.OrdinalIgnoreCase)
                && !s.Equals("CompletedAccepted", StringComparison.OrdinalIgnoreCase)
                && !s.Equals("Completed", StringComparison.OrdinalIgnoreCase)))
        {
            return Results.Conflict(new
            {
                errorCode = "HND_MILESTONES_INCOMPLETE",
                title = "Milestones not accepted",
                detail = "All project milestones must be accepted before final handover closure.",
                status = 409
            });
        }

        var hasOpenIssues = await db.Set<ProjectTask>().AsNoTracking()
            .AnyAsync(t => t.ProjectId == projectId
                && (t.OwnerIssueStatus == "Flagged" || t.OwnerIssueStatus == "Open"), ct);
        if (hasOpenIssues)
        {
            return Results.Conflict(new
            {
                errorCode = "HND_OPEN_ISSUES_REMAIN",
                title = "Open rectification issues remain",
                detail = "Resolve all Owner-flagged tasks before accepting final handover.",
                status = 409
            });
        }

        var claims = await db.Set<MilestoneClaim>().AsNoTracking()
            .Where(c => c.ProjectId == projectId)
            .ToListAsync(ct);
        var hasUnsettledClaims = claims.Any(c =>
            c.Status is "Submitted" or "ClarificationRequested" or "Approved" or "PaidSent" or "Disputed");
        if (hasUnsettledClaims)
        {
            return Results.Conflict(new
            {
                errorCode = "HND_OUTSTANDING_CLAIMS",
                title = "Outstanding financial claims remain",
                detail = "All active claims must be reconciled before project completion closure (5% DLP retention remains held safely until DLP expiry).",
                status = 409
            });
        }

        var now = DateTimeOffset.UtcNow;
        var prevProjectStatus = project.Status;
        handover.Status = "Accepted";
        handover.AcknowledgedByOwnerUserId = actor.UserId;
        handover.AcceptedByOwnerAt = now;
        handover.IsFinalLocked = true;
        handover.FinalPaymentCleared = claims.Any(c => c.Status == "PaidAcknowledged");

        project.Status = "COMPLETED";
        project.UpdatedAt = now;
        project.RowVersion += 1;

        db.Set<ProjectStatusHistory>().Add(new ProjectStatusHistory
        {
            Id = "psh_" + Guid.NewGuid().ToString("N")[..14],
            ProjectId = projectId,
            PreviousStatus = prevProjectStatus,
            NewStatus = "COMPLETED",
            ChangedByUserId = actor.UserId,
            ReasonOrNotes = "Project Owner acknowledged digital handover and finalized project closure.",
            CreatedAt = now
        });

        db.Set<AuditLogEvent>().Add(new AuditLogEvent
        {
            Id = "aud_" + Guid.NewGuid().ToString("N")[..16],
            EntityType = "Project",
            EntityId = projectId,
            ActionType = "ProjectCompleted",
            ActorUserId = actor.UserId,
            ActorRole = "ProjectOwner",
            Summary = $"Owner finalized handover {handover.Id} and moved {project.ProjectCode} to COMPLETED.",
            OccurredAt = now,
            RequestId = http.TraceIdentifier
        });

        db.Set<HandoverEvent>().Add(new HandoverEvent
        {
            Id = "hev_" + Guid.NewGuid().ToString("N")[..14],
            HandoverId = handover.Id,
            ProjectId = projectId,
            EventType = "OwnerAcknowledged",
            ActorUserId = actor.UserId,
            Reason = "Project Owner acknowledged digital handover package and accepted completion.",
            OccurredAt = now
        });

        await db.SaveChangesAsync(ct);
        return Results.Ok(handover);
    }

    private sealed record ClaimProjectInviteInput(string? InviteCode);
    private sealed record DeclineProjectInviteInput(string? Reason);

    private static async Task<IResult> ListOwnerProjectInvites(
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = await ResolveOwnerAsync(http, ct);
        if (error is not null || actor is null) return error!;

        var owner = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == actor.UserId, ct);
        if (owner is null) return Results.Unauthorized();

        var ownerEmail = owner.Email.Trim().ToLowerInvariant();
        var now = DateTimeOffset.UtcNow;
        var inviteRows = await PrivateProjectLinkingHelper.LoadAllActiveInviteRowsAsync(db, ct);

        var seenProjects = new HashSet<string>(StringComparer.Ordinal);
        var matchedInvites = new List<PrivateProjectInviteRecord>();
        foreach (var (_, inv) in inviteRows)
        {
            if (!seenProjects.Add(inv.ProjectId)) continue;
            if (inv.Status is not ("PendingOwnerLink" or "PendingClaim")) continue;
            if (inv.ExpiresAt <= now) continue;
            if (string.IsNullOrWhiteSpace(inv.InvitedOwnerEmail)
                || !string.Equals(inv.InvitedOwnerEmail.Trim(), ownerEmail, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            matchedInvites.Add(inv);
        }

        if (matchedInvites.Count == 0)
        {
            return Results.Ok(new { items = Array.Empty<object>() });
        }

        var projIds = matchedInvites.Select(i => i.ProjectId).ToArray();
        var projects = await db.Projects.AsNoTracking()
            .Where(p => projIds.Contains(p.Id) && p.OwnerUserId == null)
            .ToDictionaryAsync(p => p.Id, ct);

        var items = new List<object>();
        foreach (var inv in matchedInvites)
        {
            if (!projects.TryGetValue(inv.ProjectId, out var proj)) continue;
            items.Add(await PrivateProjectLinkingHelper.BuildOwnerInviteDtoAsync(db, inv, proj, ct));
        }

        return Results.Ok(new { items });
    }

    private static async Task<IResult> AcceptOwnerProjectInvite(
        string inviteId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = await ResolveOwnerAsync(http, ct);
        if (error is not null || actor is null) return error!;

        var owner = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == actor.UserId, ct);
        if (owner is null) return Results.Unauthorized();

        var inviteRows = await PrivateProjectLinkingHelper.LoadAllActiveInviteRowsAsync(db, ct);
        var match = inviteRows.FirstOrDefault(x => string.Equals(x.Invite.Id, inviteId, StringComparison.Ordinal));
        if (match.Row is null || match.Invite is null) return Results.NotFound(new { error = "Project invitation not found." });

        var (row, inv) = match;
        if (inv.Status is not ("PendingOwnerLink" or "PendingClaim"))
        {
            return Results.Conflict(new { error = $"Invitation is already '{inv.Status}'." });
        }
        var now = DateTimeOffset.UtcNow;
        if (inv.ExpiresAt <= now)
        {
            return Results.Conflict(new { error = "Invitation has expired. Ask the Contractor PM to resend a fresh code." });
        }
        if (!string.IsNullOrWhiteSpace(inv.InvitedOwnerEmail)
            && !string.Equals(inv.InvitedOwnerEmail.Trim(), owner.Email.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return Results.Forbid();
        }

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == inv.ProjectId, ct);
        if (project is null) return Results.NotFound();
        if (!string.IsNullOrWhiteSpace(project.OwnerUserId) && !string.Equals(project.OwnerUserId, owner.Id, StringComparison.Ordinal))
        {
            return Results.Conflict(new { error = "This project is already connected to another Owner account." });
        }

        var agreement = await PrivateProjectLinkingHelper.BindOwnerAndActivateAgreementAsync(db, row, inv, project, owner, now, ct);
        await db.SaveChangesAsync(ct);

        return Results.Ok(new
        {
            projectId = project.Id,
            agreementId = agreement.Id,
            status = "Linked"
        });
    }

    private static async Task<IResult> ClaimOwnerProjectByCode(
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = await ResolveOwnerAsync(http, ct);
        if (error is not null || actor is null) return error!;

        var owner = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == actor.UserId, ct);
        if (owner is null) return Results.Unauthorized();

        var input = await http.Request.ReadFromJsonAsync<ClaimProjectInviteInput>(ct);
        var normalizedCode = (input?.InviteCode ?? string.Empty).Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(normalizedCode))
        {
            return Results.BadRequest(new { error = "Enter a valid project join code (e.g. BZ-XXXXXX)." });
        }

        var row = await db.Set<ProjectStatusHistory>()
            .Where(h => h.PreviousStatus == PrivateProjectLinkingHelper.HistoryKindActive && h.NewStatus == normalizedCode)
            .OrderByDescending(h => h.CreatedAt)
            .FirstOrDefaultAsync(ct);
        var inv = row is null ? null : PrivateProjectLinkingHelper.TryDeserialize(row.ReasonOrNotes);
        if (row is null || inv is null)
        {
            return Results.NotFound(new { error = "No active project invitation matched that join code." });
        }
        if (inv.Status is not ("PendingOwnerLink" or "PendingClaim"))
        {
            return Results.Conflict(new { error = $"This join code is already '{inv.Status}'." });
        }
        var now = DateTimeOffset.UtcNow;
        if (inv.ExpiresAt <= now)
        {
            return Results.Conflict(new { error = "This join code has expired. Ask your Contractor PM for a new one." });
        }

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == inv.ProjectId, ct);
        if (project is null) return Results.NotFound();
        if (!string.IsNullOrWhiteSpace(project.OwnerUserId) && !string.Equals(project.OwnerUserId, owner.Id, StringComparison.Ordinal))
        {
            return Results.Conflict(new { error = "This project is already linked to another Owner account." });
        }

        var agreement = await PrivateProjectLinkingHelper.BindOwnerAndActivateAgreementAsync(db, row, inv, project, owner, now, ct);
        await db.SaveChangesAsync(ct);

        return Results.Ok(new
        {
            projectId = project.Id,
            agreementId = agreement.Id,
            title = project.Title,
            status = "Linked"
        });
    }

    private static async Task<IResult> DeclineOwnerProjectInvite(
        string inviteId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = await ResolveOwnerAsync(http, ct);
        if (error is not null || actor is null) return error!;

        var owner = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == actor.UserId, ct);
        if (owner is null) return Results.Unauthorized();

        var inviteRows = await PrivateProjectLinkingHelper.LoadAllActiveInviteRowsAsync(db, ct);
        var match = inviteRows.FirstOrDefault(x => string.Equals(x.Invite.Id, inviteId, StringComparison.Ordinal));
        if (match.Row is null || match.Invite is null) return Results.NotFound();

        var (row, inv) = match;
        if (!string.IsNullOrWhiteSpace(inv.InvitedOwnerEmail)
            && !string.Equals(inv.InvitedOwnerEmail.Trim(), owner.Email.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return Results.Forbid();
        }
        if (inv.Status is not ("PendingOwnerLink" or "PendingClaim"))
        {
            return Results.Conflict(new { error = $"Invitation is already '{inv.Status}'." });
        }

        var input = await http.Request.ReadFromJsonAsync<DeclineProjectInviteInput>(ct);
        var now = DateTimeOffset.UtcNow;
        inv.Status = "Declined";
        inv.DeclinedAt = now;
        inv.DeclineReason = input?.Reason?.Trim();
        inv.UpdatedAt = now;
        row.ReasonOrNotes = PrivateProjectLinkingHelper.SerializePayload(inv);

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == inv.ProjectId, ct);
        if (project is not null && project.OwnerUserId is null)
        {
            project.PrivateOwnerLinkStatus = "Declined";
            project.UpdatedAt = now;
            project.RowVersion += 1;
        }

        await db.SaveChangesAsync(ct);
        return Results.Ok(new { id = inv.Id, status = "Declined" });
    }
}
