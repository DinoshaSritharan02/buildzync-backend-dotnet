using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BuildZync.Api.Endpoints.Shared;
using BuildZync.Application.Identity;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Procurement;
using BuildZync.Domain.Modules.Workforce;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Api.Endpoints.Tender;

public sealed record CreateWbsMilestoneInput(string Title, string? PhaseName = null, string? TargetCompletionDate = null);
public sealed record CreateWbsTaskInput(string MilestoneId, string Title, string? Description = null, string? AssignedSupervisorId = null, string? AssigneeName = null, string? DueDate = null, string? InstructionText = null, bool IsRectificationTask = false, string? ParentTaskId = null);
public sealed record TaskReturnInput(string Reason);
public sealed record TaskRectifyInput(string Title, string InstructionText);
public sealed record UploadProjectDocumentInput(string? DocId = null, string? Title = null, string Category = "Architectural", string Revision = "v1.0", string FileName = "document.pdf", long? FileSizeBytes = null, string? FileMimeType = null, string? FileUrl = null, bool RequiresAcknowledgement = false, bool PublishImmediately = false, string? FileAssetId = null);
public sealed record TechCheckDocumentInput(string? Outcome = null);
public sealed record WithdrawDocumentInput(string? Reason = null);
public sealed record PostDocumentNoteInput(string Text, string? Revision = null);
public sealed record CreateProcurementRequestInput(string MaterialName, string? Specification = null, string? Unit = null, decimal RequestedQty = 1m, string? NeedByDate = null, string? TaskId = null, bool RequiresOwnerSelection = false);
public sealed record IssueProcurementPoInput(string? MaterialRequestId = null, string VendorId = "", string? VendorName = null, string MaterialName = "", string? Specification = null, string? Unit = null, decimal OrderedQty = 1m, decimal UnitPriceLkr = 1m, string? ExpectedDeliveryDate = null);
public sealed record AttestProcurementReceiptInput(string PoId, string DeliveryNoteNo, decimal AcceptedQty = 0m, decimal DamagedQty = 0m, decimal RejectedQty = 0m, string[]? PhotoUrls = null, string? Notes = null, string? VehicleNo = null);
public sealed record ResolveProcurementReceiptInput(string ResolutionNotes);
public sealed record DisputePaymentInput(string DisputeNotes);
public sealed record UpdateVariationInput(string? Title = null, string? Category = null, long? CostImpactLkr = null, int? ScheduleDays = null, string? Justification = null);
public sealed record UpsertHandoverPackageInput(string Action, string? ChecklistItemId = null, string? Title = null, string? Category = null, bool? IsRequired = null, string? Provider = null, int? DurationYears = null, string? IssueDate = null, string? ExpiryDate = null, string? DrawingNumber = null, string? Discipline = null, string? Revision = null, string? FileName = null, string? WarrantyId = null, string? DrawingId = null, string? Notes = null);

/// <summary>
/// PostgreSQL-backed active project execution mutation endpoints for BuildZync Web Contractor (WBS, Documents, Procurement, Finance Disputes, Variations, Handover).
/// </summary>
public static class ContractorActiveExecutionEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapContractorActiveExecutionEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app.MapGroup("")
            .WithTags("Contractor - Active Project Execution")
            .RequireCors("BuildZyncSessionBrowser");

        group.MapPost("/v1/contractor/projects/{projectId}/milestones", CreateMilestone);
        group.MapPost("/v1/contractor/projects/{projectId}/tasks", CreateTask);
        group.MapPost("/v1/contractor/projects/{projectId}/wbs/tasks/{taskId}/publish", PublishTaskToOwner);
        group.MapPost("/v1/contractor/projects/{projectId}/wbs/tasks/{taskId}/return", ReturnTaskForCorrection);
        group.MapPost("/v1/contractor/projects/{projectId}/wbs/tasks/{taskId}/rectify", DispatchRectificationTask);

        group.MapPost("/v1/contractor/projects/{projectId}/documents/upload", UploadDocumentRevision);
        group.MapPost("/v1/contractor/projects/{projectId}/documents/{docId}/revisions/{revId}/tech-check", TechCheckRevision);
        group.MapPost("/v1/contractor/projects/{projectId}/documents/{docId}/revisions/{revId}/publish", PublishDocumentRevision);
        group.MapPost("/v1/contractor/projects/{projectId}/documents/{docId}/revisions/{revId}/withdraw", WithdrawDocumentRevision);
        group.MapPost("/v1/contractor/projects/{projectId}/documents/{docId}/notes", PostDocumentNote);

        group.MapPost("/v1/contractor/projects/{projectId}/procurement/requests", CreateMaterialRequest);
        group.MapPost("/v1/contractor/projects/{projectId}/procurement/purchase-orders", IssuePurchaseOrder);
        group.MapPost("/v1/contractor/projects/{projectId}/procurement/receipts", AttestGateReceipt);
        group.MapPost("/v1/contractor/projects/{projectId}/procurement/receipts/{receiptId}/resolve", ResolveGrnDiscrepancy);

        group.MapPost("/v1/contractor/payments/{paymentId}/dispute", DisputeExternalPayment);

        group.MapPatch("/v1/contractor/projects/{projectId}/variations/{variationId}", UpdateVariation);
        group.MapPost("/v1/contractor/projects/{projectId}/variations/{variationId}/pm-submit", SubmitVariation);
        group.MapPost("/v1/contractor/projects/{projectId}/variations/{variationId}/pm-withdraw", WithdrawVariation);
        group.MapPost("/v1/contractor/projects/{projectId}/variations/{variationId}/pm-apply-baseline", ApplyVariationToBaseline);
        group.MapDelete("/v1/contractor/projects/{projectId}/variations/{variationId}", DeleteVariationDraft);

        group.MapPost("/v1/contractor/projects/{projectId}/handover/package", MutateHandoverPackage);

        return app;
    }

    private static async Task<WorkPackage> EnsureWorkPackageAsync(string projectId, BuildZyncDbContext db, CancellationToken ct)
    {
        var wp = await db.Set<WorkPackage>().FirstOrDefaultAsync(w => w.ProjectId == projectId, ct);
        if (wp is not null) return wp;

        wp = new WorkPackage
        {
            Id = "wp_" + Guid.NewGuid().ToString("N")[..12],
            ProjectId = projectId,
            Code = "WP-01",
            Title = "General Construction Package",
            DisplayOrder = 1,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Set<WorkPackage>().Add(wp);
        return wp;
    }

    private static async Task<IResult> CreateMilestone(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct, allowDuringHandover: false) is { } blocked) return blocked;

        var input = await http.Request.ReadFromJsonAsync<CreateWbsMilestoneInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.Title)) return Results.BadRequest(new { error = "Milestone title is required." });

        var wp = await EnsureWorkPackageAsync(projectId, db, ct);
        var nextOrder = await db.Set<Milestone>().CountAsync(m => m.ProjectId == projectId, ct) + 1;
        var targetDate = DateOnly.TryParse(input.TargetCompletionDate, out var td) ? td : DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(3));

        var ms = new Milestone
        {
            Id = "ms_" + Guid.NewGuid().ToString("N")[..14],
            ProjectId = projectId,
            WorkPackageId = wp.Id,
            Title = input.Title.Trim(),
            SequenceOrder = nextOrder,
            WeightPercentage = 10m,
            TargetDate = targetDate,
            Status = "Pending",
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Set<Milestone>().Add(ms);
        await db.SaveChangesAsync(ct);

        return Results.Created($"/v1/contractor/projects/{projectId}/milestones/{ms.Id}", new
        {
            id = ms.Id,
            projectId = ms.ProjectId,
            title = ms.Title,
            phaseName = string.IsNullOrWhiteSpace(input.PhaseName) ? ms.Title : input.PhaseName.Trim(),
            orderIndex = ms.SequenceOrder,
            targetCompletionDate = ms.TargetDate.ToString("yyyy-MM-dd"),
            percentComplete = 0,
            status = ms.Status,
            tasks = Array.Empty<object>()
        });
    }

    private static async Task<IResult> CreateTask(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var input = await http.Request.ReadFromJsonAsync<CreateWbsTaskInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.Title)) return Results.BadRequest(new { error = "Task title is required." });

        var ms = await db.Set<Milestone>().FirstOrDefaultAsync(m => m.Id == input.MilestoneId && m.ProjectId == projectId, ct)
            ?? await db.Set<Milestone>().FirstOrDefaultAsync(m => m.ProjectId == projectId, ct);
        if (ms is null)
        {
            var wp = await EnsureWorkPackageAsync(projectId, db, ct);
            ms = new Milestone
            {
                Id = "ms_" + Guid.NewGuid().ToString("N")[..14],
                ProjectId = projectId,
                WorkPackageId = wp.Id,
                Title = "Site Works Baseline",
                SequenceOrder = 1,
                WeightPercentage = 100m,
                TargetDate = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(3)),
                Status = "InProgress",
                CreatedAt = DateTimeOffset.UtcNow
            };
            db.Set<Milestone>().Add(ms);
        }

        string? assigneeId = null;
        if (!string.IsNullOrWhiteSpace(input.AssignedSupervisorId))
        {
            var candidateId = input.AssignedSupervisorId.Trim();
            var userExists = await db.Users.AnyAsync(
                u => u.Id == candidateId
                     && (u.OrganisationId == orgId
                         || db.Set<OrganisationMembership>().Any(m =>
                             m.OrgId == orgId && m.UserId == u.Id && m.Status == "Active" && m.RevokedAt == null)),
                ct);
            if (userExists)
            {
                assigneeId = candidateId;
            }
            else
            {
                // Allow passing a StaffInvitation ID and resolve to its accepted User ID when available
                var acceptedUserId = await db.Set<StaffInvitation>()
                    .AsNoTracking()
                    .Where(inv => inv.Id == candidateId && inv.OrgId == orgId && inv.AcceptedUserId != null)
                    .Select(inv => inv.AcceptedUserId)
                    .FirstOrDefaultAsync(ct);
                if (!string.IsNullOrWhiteSpace(acceptedUserId))
                {
                    assigneeId = acceptedUserId;
                }
            }
        }

        var count = await db.Set<ProjectTask>().CountAsync(t => t.ProjectId == projectId, ct);
        var now = DateTimeOffset.UtcNow;
        var dueDate = DateOnly.TryParse(input.DueDate, out var dd) ? dd : DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30));

        var task = new ProjectTask
        {
            Id = "tsk_" + Guid.NewGuid().ToString("N")[..14],
            ProjectId = projectId,
            MilestoneId = ms.Id,
            WorkPackageId = ms.WorkPackageId,
            TaskCode = $"TSK-{count + 1:000}",
            Title = input.Title.Trim(),
            Description = input.Description?.Trim() ?? input.Title.Trim(),
            AssignedToUserId = assigneeId,
            Status = "NotStarted",
            PlannedStartDate = DateOnly.FromDateTime(now.UtcDateTime),
            PlannedEndDate = dueDate,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Set<ProjectTask>().Add(task);
        await db.SaveChangesAsync(ct);

        var users = new Dictionary<string, string>();
        if (assigneeId is not null)
        {
            var nm = await db.Users.Where(u => u.Id == assigneeId).Select(u => u.FullName).FirstOrDefaultAsync(ct);
            if (nm is not null) users[assigneeId] = nm;
        }
        return Results.Created($"/v1/contractor/projects/{projectId}/tasks/{task.Id}", ContractorOperationsEndpoints.MapProjectTaskPublic(task, users));
    }

    private static async Task<IResult> PublishTaskToOwner(string projectId, string taskId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct);
        if (project is null) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var task = await db.Set<ProjectTask>().FirstOrDefaultAsync(t => t.Id == taskId && t.ProjectId == projectId, ct);
        if (task is null) return Results.NotFound();

        var now = DateTimeOffset.UtcNow;
        var prevState = task.Status;
        var wasFlagged = task.OwnerIssueStatus == "Flagged";
        task.PublishedToOwner = true;
        task.PublishedByPmUserId = actor.UserId;
        task.PublishedAt = now;
        if (wasFlagged)
        {
            task.OwnerIssueStatus = "Rectified";
        }
        else if (task.OwnerIssueStatus == "Returned")
        {
            task.OwnerIssueStatus = "None";
        }
        if (task.CompletionPct >= 100) task.Status = wasFlagged ? "ReinspectionRequired" : "Published";
        task.UpdatedAt = now;
        task.RowVersion += 1;

        // If publishing a completed rectification subtask, transition parent flagged task to ReinspectionRequired cleanly
        if (task.TaskCode.StartsWith("RCT-", StringComparison.OrdinalIgnoreCase))
        {
            var parentTask = await db.Set<ProjectTask>().FirstOrDefaultAsync(t => t.ProjectId == projectId && t.RectificationSubtaskId == task.Id, ct);
            if (parentTask is not null && parentTask.OwnerIssueStatus == "Flagged")
            {
                parentTask.OwnerIssueStatus = "Rectified";
                parentTask.Status = "ReinspectionRequired";
                parentTask.PublishedToOwner = true;
                parentTask.PublishedAt = now;
                if (!string.IsNullOrWhiteSpace(task.EvidencePhotos) && task.EvidencePhotos != "[]")
                {
                    parentTask.EvidencePhotos = task.EvidencePhotos;
                }
                parentTask.RowVersion += 1;
                db.Set<TaskDefectEvent>().Add(new TaskDefectEvent
                {
                    Id = "tde_" + Guid.NewGuid().ToString("N")[..14],
                    TaskId = parentTask.Id,
                    ProjectId = projectId,
                    RoundNo = (int)parentTask.RowVersion,
                    EventType = "ContractorRepublished",
                    ActorUserId = actor.UserId,
                    IssueNote = $"Rectification work '{task.Title}' verified by Contractor PM and published for Owner reinspection.",
                    RectificationTaskId = task.Id,
                    CreatedAt = now
                });
            }
        }
        else if (wasFlagged)
        {
            db.Set<TaskDefectEvent>().Add(new TaskDefectEvent
            {
                Id = "tde_" + Guid.NewGuid().ToString("N")[..14],
                TaskId = task.Id,
                ProjectId = projectId,
                RoundNo = (int)task.RowVersion,
                EventType = "ContractorRepublished",
                ActorUserId = actor.UserId,
                IssueNote = "Updated site completion evidence approved by PM for Owner reinspection.",
                CreatedAt = now
            });
        }

        var ms = await db.Set<Milestone>().FirstOrDefaultAsync(m => m.Id == task.MilestoneId && m.ProjectId == projectId, ct);
        if (ms is not null && (ms.Status == "Pending" || ms.Status == "CorrectionRequired" || ms.Status == "InProgress"))
        {
            var otherUnpublished = await db.Set<ProjectTask>().AnyAsync(t => t.ProjectId == projectId && t.MilestoneId == ms.Id && t.Id != task.Id && !t.PublishedToOwner, ct);
            ms.Status = otherUnpublished ? "InProgress" : "Reported";
        }

        if (!string.IsNullOrWhiteSpace(project.OwnerUserId))
        {
            db.Set<Notification>().Add(new Notification
            {
                Id = "ntf_" + Guid.NewGuid().ToString("N")[..14],
                RecipientUserId = project.OwnerUserId,
                ProjectId = projectId,
                Category = "Progress",
                Title = wasFlagged ? $"Reinspection Ready: {task.Title}" : $"Task Published for Review: {task.Title}",
                Body = "Contractor PM verified site completion photos and published this task for your inspection.",
                SourceEntityId = task.Id,
                DeepLinkRoute = $"/workspace/{projectId}/progress/{task.MilestoneId}",
                IsRead = false,
                CreatedAt = now
            });
        }

        db.Set<TaskStateEvent>().Add(new TaskStateEvent
        {
            Id = "tse_" + Guid.NewGuid().ToString("N")[..14],
            TaskId = task.Id,
            ProjectId = projectId,
            EventType = "PublishedToOwner",
            FromState = prevState,
            ToState = task.Status,
            ActorUserId = actor.UserId,
            Reason = "Published by Contractor PM.",
            OccurredAt = now
        });
        await db.SaveChangesAsync(ct);
        return Results.Ok(ContractorOperationsEndpoints.MapProjectTaskPublic(task, new Dictionary<string, string>()));
    }

    private static async Task<IResult> ReturnTaskForCorrection(string projectId, string taskId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var task = await db.Set<ProjectTask>().FirstOrDefaultAsync(t => t.Id == taskId && t.ProjectId == projectId, ct);
        if (task is null) return Results.NotFound();

        var input = await http.Request.ReadFromJsonAsync<TaskReturnInput>(ct);
        var now = DateTimeOffset.UtcNow;
        task.PublishedToOwner = false;
        task.Status = "InProgress";
        task.OwnerIssueStatus = "Returned";
        task.CompletionPct = Math.Max(0, task.CompletionPct - 20);
        task.OwnerIssueNote = string.IsNullOrWhiteSpace(input?.Reason) ? "Returned for rework by Contractor PM." : input.Reason.Trim();
        task.UpdatedAt = now;
        task.RowVersion += 1;

        db.Set<TaskStateEvent>().Add(new TaskStateEvent
        {
            Id = "tse_" + Guid.NewGuid().ToString("N")[..14],
            TaskId = task.Id,
            ProjectId = projectId,
            EventType = "ReturnedForCorrection",
            ToState = "InProgress",
            ActorUserId = actor.UserId,
            Reason = task.OwnerIssueNote,
            OccurredAt = now
        });
        if (!string.IsNullOrWhiteSpace(task.AssignedToUserId))
        {
            db.Set<Notification>().Add(new Notification
            {
                Id = "ntf_" + Guid.NewGuid().ToString("N")[..14],
                RecipientUserId = task.AssignedToUserId,
                ProjectId = projectId,
                Category = "Quality",
                Title = $"Task Returned for Rework: {task.Title}",
                Body = task.OwnerIssueNote,
                SourceEntityId = task.Id,
                DeepLinkRoute = $"/supervisor/sites/{projectId}?tab=tasks",
                IsRead = false,
                CreatedAt = now
            });
        }
        await db.SaveChangesAsync(ct);
        return Results.Ok(ContractorOperationsEndpoints.MapProjectTaskPublic(task, new Dictionary<string, string>()));
    }

    private static async Task<IResult> DispatchRectificationTask(string projectId, string taskId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();

        var parent = await db.Set<ProjectTask>().FirstOrDefaultAsync(t => t.Id == taskId && t.ProjectId == projectId, ct);
        if (parent is null) return Results.NotFound();

        var input = await http.Request.ReadFromJsonAsync<TaskRectifyInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.Title)) return Results.BadRequest();

        var now = DateTimeOffset.UtcNow;
        var count = await db.Set<ProjectTask>().CountAsync(t => t.ProjectId == projectId, ct);
        var rect = new ProjectTask
        {
            Id = "rct_" + Guid.NewGuid().ToString("N")[..14],
            ProjectId = projectId,
            MilestoneId = parent.MilestoneId,
            WorkPackageId = parent.WorkPackageId,
            TaskCode = $"RCT-{count + 1:000}",
            Title = input.Title.Trim(),
            Description = input.InstructionText.Trim(),
            AssignedToUserId = parent.AssignedToUserId,
            Status = "InProgress",
            PlannedStartDate = DateOnly.FromDateTime(now.UtcDateTime),
            PlannedEndDate = parent.PlannedEndDate,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Set<ProjectTask>().Add(rect);
        parent.RectificationSubtaskId = rect.Id;
        parent.UpdatedAt = now;

        db.Set<TaskDefectEvent>().Add(new TaskDefectEvent
        {
            Id = "tde_" + Guid.NewGuid().ToString("N")[..14],
            TaskId = parent.Id,
            ProjectId = projectId,
            RoundNo = (int)parent.RowVersion,
            EventType = "RectificationDispatched",
            ActorUserId = actor.UserId,
            IssueNote = $"PM dispatched site rectification task: {rect.Title}",
            RectificationTaskId = rect.Id,
            CreatedAt = now
        });

        if (!string.IsNullOrWhiteSpace(rect.AssignedToUserId))
        {
            db.Set<Notification>().Add(new Notification
            {
                Id = "ntf_" + Guid.NewGuid().ToString("N")[..14],
                RecipientUserId = rect.AssignedToUserId,
                ProjectId = projectId,
                Category = "Quality",
                Title = $"Rectification Assigned: {rect.Title}",
                Body = input.InstructionText.Trim(),
                SourceEntityId = rect.Id,
                DeepLinkRoute = $"/supervisor/sites/{projectId}?tab=tasks",
                IsRead = false,
                CreatedAt = now
            });
        }
        await db.SaveChangesAsync(ct);

        return Results.Created($"/v1/contractor/projects/{projectId}/tasks/{rect.Id}", new
        {
            parentTask = ContractorOperationsEndpoints.MapProjectTaskPublic(parent, new Dictionary<string, string>()),
            rectificationTask = ContractorOperationsEndpoints.MapProjectTaskPublic(rect, new Dictionary<string, string>())
        });
    }

    private static async Task<IResult> UploadDocumentRevision(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null || string.IsNullOrWhiteSpace(orgId)) return error ?? Results.Forbid();
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var input = await http.Request.ReadFromJsonAsync<UploadProjectDocumentInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.Revision)) return Results.BadRequest(new { error = "Revision is required." });

        var now = DateTimeOffset.UtcNow;
        ProjectDocument? doc = null;
        if (!string.IsNullOrWhiteSpace(input.DocId))
        {
            doc = await db.Set<ProjectDocument>().FirstOrDefaultAsync(d => d.Id == input.DocId && d.ProjectId == projectId, ct);
            if (doc is null) return Results.NotFound(new { error = "Target document not found." });
        }

        if (doc is null)
        {
            if (string.IsNullOrWhiteSpace(input.Title)) return Results.BadRequest(new { error = "Document title is required." });
            doc = new ProjectDocument
            {
                Id = "doc_" + Guid.NewGuid().ToString("N")[..14],
                ProjectId = projectId,
                Category = input.Category,
                Title = input.Title.Trim(),
                DocCode = $"DOC-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                CurrentRevision = input.Revision.Trim(),
                FileUrl = input.FileUrl ?? $"/assets/documents/{input.FileName}",
                Status = "Current",
                UploadedByUserId = actor.UserId,
                RequiresOwnerAcknowledgement = input.RequiresAcknowledgement,
                OwnerPublicationStatus = input.PublishImmediately ? "Published" : "Internal",
                CreatedAt = now,
                UpdatedAt = now
            };
            db.Set<ProjectDocument>().Add(doc);
        }
        else
        {
            var dup = await db.Set<DocumentRevision>().AnyAsync(r => r.DocumentId == doc.Id && r.RevisionCode == input.Revision.Trim(), ct);
            if (dup) return Results.Conflict(new { error = $"Revision '{input.Revision}' already exists." });
            if (input.PublishImmediately)
            {
                var prior = await db.Set<DocumentRevision>().Where(r => r.DocumentId == doc.Id && r.PublicationState == "Published").ToListAsync(ct);
                foreach (var p in prior) p.PublicationState = "Superseded";
                doc.OwnerPublicationStatus = "Published";
            }
            doc.CurrentRevision = input.Revision.Trim();
            doc.UpdatedAt = now;
        }

        string assetId;
        var cleanFile = string.IsNullOrWhiteSpace(input.FileName) ? "document.pdf" : input.FileName.Trim();
        if (!string.IsNullOrWhiteSpace(input.FileAssetId))
        {
            var requestedAssetId = input.FileAssetId.Trim();
            var existingAsset = await db.Set<FileAsset>().FirstOrDefaultAsync(
                a => a.Id == requestedAssetId
                    && a.UploadedByUserId == actor.UserId
                    && (a.StorageState == "Active" || a.StorageState == "Stored"),
                ct);
            if (existingAsset is null)
            {
                return Results.NotFound(new { error = "Uploaded file asset was not found or upload was not completed." });
            }

            existingAsset.ProjectId ??= projectId;
            existingAsset.OrgId ??= orgId;
            existingAsset.AccessClass = input.PublishImmediately ? "OwnerShared" : "ContractorPrivate";
            assetId = existingAsset.Id;
            doc.FileUrl = $"/v1/files/{assetId}/download-url";
        }
        else
        {
            assetId = "ast_doc_" + Guid.NewGuid().ToString("N")[..14];
            db.Set<FileAsset>().Add(new FileAsset
            {
                Id = assetId,
                ProjectId = projectId,
                OrgId = orgId,
                UploadedByUserId = actor.UserId,
                ObjectKey = $"docs/{projectId}/{doc.Id}/{Guid.NewGuid():N}_{cleanFile}",
                MimeType = string.IsNullOrWhiteSpace(input.FileMimeType) ? "application/pdf" : input.FileMimeType,
                SizeBytes = Math.Max(1024, input.FileSizeBytes ?? 2048000),
                Sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{projectId}:{doc.Id}:{cleanFile}:{now.UtcTicks}"))).ToLowerInvariant(),
                AccessClass = input.PublishImmediately ? "OwnerShared" : "ContractorPrivate",
                StorageState = "Active",
                CreatedAt = now
            });
        }

        db.Set<DocumentRevision>().Add(new DocumentRevision
        {
            Id = "rev_" + Guid.NewGuid().ToString("N")[..14],
            DocumentId = doc.Id,
            ProjectId = projectId,
            RevisionCode = input.Revision.Trim(),
            FileAssetId = assetId,
            UploadedByUserId = actor.UserId,
            ReviewState = input.PublishImmediately ? "Reviewed" : "Draft",
            PublicationState = input.PublishImmediately ? "Published" : "Internal",
            PublishedByPmUserId = input.PublishImmediately ? actor.UserId : null,
            PublishedAt = input.PublishImmediately ? now : null,
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        var docs = await ContractorOperationsEndpoints.BuildProjectDocumentDtosAsync(db, projectId, false, ct);
        return Results.Created($"/v1/contractor/projects/{projectId}/documents/{doc.Id}", new { items = docs, documentId = doc.Id });
    }

    private static async Task<IResult> TechCheckRevision(string projectId, string docId, string revId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var rev = await db.Set<DocumentRevision>().FirstOrDefaultAsync(r => r.Id == revId && r.DocumentId == docId && r.ProjectId == projectId, ct);
        if (rev is null) return Results.NotFound();
        if (rev.PublicationState == "Withdrawn") return Results.BadRequest(new { error = "Cannot technical-check a withdrawn revision." });

        rev.ReviewState = "Reviewed";
        await db.SaveChangesAsync(ct);
        var docs = await ContractorOperationsEndpoints.BuildProjectDocumentDtosAsync(db, projectId, false, ct);
        return Results.Ok(new { items = docs });
    }

    private static async Task<IResult> PublishDocumentRevision(string projectId, string docId, string revId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var doc = await db.Set<ProjectDocument>().FirstOrDefaultAsync(d => d.Id == docId && d.ProjectId == projectId, ct);
        var rev = await db.Set<DocumentRevision>().FirstOrDefaultAsync(r => r.Id == revId && r.DocumentId == docId && r.ProjectId == projectId, ct);
        if (doc is null || rev is null) return Results.NotFound();
        if (rev.PublicationState == "Withdrawn") return Results.BadRequest(new { error = "Cannot publish a withdrawn revision." });

        var others = await db.Set<DocumentRevision>().Where(r => r.DocumentId == docId && r.Id != revId && r.PublicationState == "Published").ToListAsync(ct);
        foreach (var o in others) o.PublicationState = "Superseded";

        var now = DateTimeOffset.UtcNow;
        rev.ReviewState = "Reviewed";
        rev.PublicationState = "Published";
        rev.PublishedByPmUserId = actor.UserId;
        rev.PublishedAt = now;
        doc.CurrentRevision = rev.RevisionCode;
        doc.OwnerPublicationStatus = "Published";
        doc.UpdatedAt = now;

        var revAsset = await db.Set<FileAsset>().FirstOrDefaultAsync(a => a.Id == rev.FileAssetId, ct);
        if (revAsset is not null && string.Equals(revAsset.AccessClass, "ContractorPrivate", StringComparison.Ordinal))
        {
            revAsset.AccessClass = "OwnerShared";
        }

        await db.SaveChangesAsync(ct);
        var docs = await ContractorOperationsEndpoints.BuildProjectDocumentDtosAsync(db, projectId, false, ct);
        return Results.Ok(new { items = docs });
    }

    private static async Task<IResult> WithdrawDocumentRevision(string projectId, string docId, string revId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();

        var rev = await db.Set<DocumentRevision>().FirstOrDefaultAsync(r => r.Id == revId && r.DocumentId == docId && r.ProjectId == projectId, ct);
        if (rev is null) return Results.NotFound();
        rev.PublicationState = "Withdrawn";
        await db.SaveChangesAsync(ct);

        var docs = await ContractorOperationsEndpoints.BuildProjectDocumentDtosAsync(db, projectId, false, ct);
        return Results.Ok(new { items = docs });
    }

    private static async Task<IResult> PostDocumentNote(string projectId, string docId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct);
        if (error is not null || actor is null) return error!;
        if (!await ContractorOperationsEndpoints.HasProjectAccessAsync(db, projectId, orgId, actor, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var input = await http.Request.ReadFromJsonAsync<PostDocumentNoteInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.Text)) return Results.BadRequest();

        var rev = await db.Set<DocumentRevision>()
            .Where(r => r.DocumentId == docId && r.ProjectId == projectId)
            .OrderByDescending(r => r.CreatedAt)
            .FirstOrDefaultAsync(ct);
        if (rev is null) return Results.NotFound();

        db.Set<DocumentComment>().Add(new DocumentComment
        {
            Id = "dcom_" + Guid.NewGuid().ToString("N")[..14],
            DocumentRevisionId = rev.Id,
            ProjectId = projectId,
            SenderUserId = actor.UserId,
            CommentText = input.Text.Trim(),
            Visibility = "ProjectTeam",
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(ct);

        var docs = await ContractorOperationsEndpoints.BuildProjectDocumentDtosAsync(db, projectId, actor.Role == ActorRole.SiteSupervisor, ct);
        return Results.Ok(new { items = docs });
    }

    private static async Task<IResult> CreateMaterialRequest(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct);
        if (error is not null || actor is null) return error!;
        if (!await ContractorOperationsEndpoints.HasProjectAccessAsync(db, projectId, orgId, actor, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var input = await http.Request.ReadFromJsonAsync<CreateProcurementRequestInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.MaterialName) || input.RequestedQty <= 0)
        {
            return Results.BadRequest(new { error = "Valid materialName and positive requestedQty are required." });
        }

        var taskId = !string.IsNullOrWhiteSpace(input.TaskId)
            && await db.Set<ProjectTask>().AnyAsync(t => t.Id == input.TaskId && t.ProjectId == projectId, ct)
            ? input.TaskId
            : await db.Set<ProjectTask>().Where(t => t.ProjectId == projectId).Select(t => t.Id).FirstOrDefaultAsync(ct);

        if (string.IsNullOrWhiteSpace(taskId))
        {
            var wp = await EnsureWorkPackageAsync(projectId, db, ct);
            var ms = await db.Set<Milestone>().FirstOrDefaultAsync(m => m.ProjectId == projectId, ct);
            if (ms is null)
            {
                ms = new Milestone { Id = "ms_" + Guid.NewGuid().ToString("N")[..14], ProjectId = projectId, WorkPackageId = wp.Id, Title = "Site Works", SequenceOrder = 1, WeightPercentage = 100m, TargetDate = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(3)), Status = "InProgress", CreatedAt = DateTimeOffset.UtcNow };
                db.Set<Milestone>().Add(ms);
            }
            var defaultTask = new ProjectTask { Id = "tsk_" + Guid.NewGuid().ToString("N")[..14], ProjectId = projectId, MilestoneId = ms.Id, WorkPackageId = wp.Id, TaskCode = "TSK-MAT", Title = "Material Procurement Stage", Status = "InProgress", PlannedStartDate = DateOnly.FromDateTime(DateTime.UtcNow), PlannedEndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)), CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
            db.Set<ProjectTask>().Add(defaultTask);
            taskId = defaultTask.Id;
        }

        var reqRow = new MaterialRequest
        {
            Id = "mreq_" + Guid.NewGuid().ToString("N")[..14],
            ProjectId = projectId,
            TaskId = taskId,
            RequestedByUserId = actor.UserId,
            MaterialName = input.MaterialName.Trim(),
            Specification = string.IsNullOrWhiteSpace(input.Specification) ? "SLS Standard Construction Grade" : input.Specification.Trim(),
            Unit = string.IsNullOrWhiteSpace(input.Unit) ? "Units" : input.Unit.Trim(),
            RequestedQty = input.RequestedQty,
            NeedByDate = DateOnly.TryParse(input.NeedByDate, out var nbd) ? nbd : DateOnly.FromDateTime(DateTime.UtcNow.AddDays(7)),
            Status = "PendingPM",
            RequiresOwnerSelection = input.RequiresOwnerSelection,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Set<MaterialRequest>().Add(reqRow);
        await db.SaveChangesAsync(ct);

        var users = await db.Users.AsNoTracking().Where(u => u.Id == actor.UserId).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return Results.Created($"/v1/contractor/projects/{projectId}/procurement/requests/{reqRow.Id}", ContractorOperationsEndpoints.MapMaterialRequestDto(reqRow, users));
    }

    private static async Task<IResult> IssuePurchaseOrder(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null || string.IsNullOrWhiteSpace(orgId)) return error ?? Results.Forbid();
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var input = await http.Request.ReadFromJsonAsync<IssueProcurementPoInput>(ct);
        if (input is null || input.OrderedQty <= 0 || input.UnitPriceLkr <= 0 || string.IsNullOrWhiteSpace(input.MaterialName))
        {
            return Results.BadRequest(new { error = "Valid vendor, materialName, orderedQty, and unitPriceLkr are required." });
        }

        var vendor = await db.Set<ExternalVendor>().FirstOrDefaultAsync(v => v.OrgId == orgId && (v.Id == input.VendorId || v.VendorName == input.VendorName), ct);
        if (vendor is null)
        {
            vendor = new ExternalVendor
            {
                Id = "ven_" + Guid.NewGuid().ToString("N")[..14],
                OrgId = orgId,
                VendorName = string.IsNullOrWhiteSpace(input.VendorName) ? "Approved External Supplier" : input.VendorName.Trim(),
                ContactPerson = "Sales Desk",
                Phone = "+94 11 200 0000",
                Address = "Colombo",
                Category = "Materials",
                CreatedAt = DateTimeOffset.UtcNow
            };
            db.Set<ExternalVendor>().Add(vendor);
        }

        MaterialRequest? reqRow = null;
        if (!string.IsNullOrWhiteSpace(input.MaterialRequestId))
        {
            reqRow = await db.Set<MaterialRequest>().FirstOrDefaultAsync(r => r.Id == input.MaterialRequestId && r.ProjectId == projectId, ct);
        }
        if (reqRow is null)
        {
            var taskId = await db.Set<ProjectTask>().Where(t => t.ProjectId == projectId).Select(t => t.Id).FirstOrDefaultAsync(ct);
            if (string.IsNullOrWhiteSpace(taskId))
            {
                var wp = await EnsureWorkPackageAsync(projectId, db, ct);
                var ms = new Milestone { Id = "ms_" + Guid.NewGuid().ToString("N")[..14], ProjectId = projectId, WorkPackageId = wp.Id, Title = "Site Procurement", SequenceOrder = 1, WeightPercentage = 100m, TargetDate = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(3)), Status = "InProgress", CreatedAt = DateTimeOffset.UtcNow };
                var t = new ProjectTask { Id = "tsk_" + Guid.NewGuid().ToString("N")[..14], ProjectId = projectId, MilestoneId = ms.Id, WorkPackageId = wp.Id, TaskCode = "TSK-PO", Title = "Procurement Task", Status = "InProgress", PlannedStartDate = DateOnly.FromDateTime(DateTime.UtcNow), PlannedEndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)), CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
                db.Set<Milestone>().Add(ms);
                db.Set<ProjectTask>().Add(t);
                taskId = t.Id;
            }
            reqRow = new MaterialRequest
            {
                Id = "mreq_" + Guid.NewGuid().ToString("N")[..14],
                ProjectId = projectId,
                TaskId = taskId,
                RequestedByUserId = actor.UserId,
                MaterialName = input.MaterialName.Trim(),
                Specification = input.Specification?.Trim() ?? "Standard Grade",
                Unit = string.IsNullOrWhiteSpace(input.Unit) ? "Units" : input.Unit.Trim(),
                RequestedQty = input.OrderedQty,
                NeedByDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)),
                Status = "Ordered",
                ReviewedByPmUserId = actor.UserId,
                CreatedAt = DateTimeOffset.UtcNow
            };
            db.Set<MaterialRequest>().Add(reqRow);
        }
        else
        {
            reqRow.Status = "Ordered";
            reqRow.ReviewedByPmUserId = actor.UserId;
        }

        var now = DateTimeOffset.UtcNow;
        var count = await db.Set<ExternalPurchaseOrder>().CountAsync(p => p.ProjectId == projectId, ct);
        var poNumber = $"PO-{now:yyyyMM}-{count + 1:000}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}";
        var totalMinor = (long)Math.Round(input.OrderedQty * input.UnitPriceLkr * 100m);

        var po = new ExternalPurchaseOrder
        {
            Id = "po_" + Guid.NewGuid().ToString("N")[..14],
            ProjectId = projectId,
            OrgId = orgId,
            VendorId = vendor.Id,
            PoNumber = poNumber,
            MaterialRequestId = reqRow.Id,
            Items = JsonSerializer.Serialize(new[]
            {
                new { materialName = input.MaterialName.Trim(), specification = input.Specification?.Trim(), unit = input.Unit?.Trim() ?? "Units", orderedQty = input.OrderedQty }
            }, Json),
            TotalAmountMinorUnits = totalMinor,
            Status = "IssuedExternal",
            ExpectedDeliveryDate = DateOnly.TryParse(input.ExpectedDeliveryDate, out var edd) ? edd : DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)),
            IssuedByUserId = actor.UserId,
            IssuedAt = now,
            CreatedAt = now
        };
        db.Set<ExternalPurchaseOrder>().Add(po);
        await db.SaveChangesAsync(ct);

        var users = await db.Users.AsNoTracking().Where(u => u.Id == actor.UserId).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return Results.Created($"/v1/contractor/projects/{projectId}/procurement/purchase-orders/{po.Id}",
            ContractorOperationsEndpoints.MapPurchaseOrderDto(po, new Dictionary<string, string> { [vendor.Id] = vendor.VendorName }, users, [], false));
    }

    private static async Task<IResult> AttestGateReceipt(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct);
        if (error is not null || actor is null) return error!;
        if (actor.Role == ActorRole.ContractorPm)
        {
            return Results.Json(new { error = "PM cannot self-attest physical site gate receipts. Assigned Site Supervisor attestation is required." }, statusCode: 403);
        }
        if (!await ContractorOperationsEndpoints.HasProjectAccessAsync(db, projectId, orgId, actor, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var input = await http.Request.ReadFromJsonAsync<AttestProcurementReceiptInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.PoId) || string.IsNullOrWhiteSpace(input.DeliveryNoteNo))
        {
            return Results.BadRequest(new { error = "poId and deliveryNoteNo are required." });
        }

        var po = await db.Set<ExternalPurchaseOrder>().FirstOrDefaultAsync(p => p.Id == input.PoId && p.ProjectId == projectId, ct);
        if (po is null) return Results.NotFound();

        var isDisputed = input.DamagedQty > 0 || input.RejectedQty > 0;
        var now = DateTimeOffset.UtcNow;
        var grnCount = await db.Set<MaterialReceipt>().CountAsync(r => r.ProjectId == projectId, ct);
        var grn = new MaterialReceipt
        {
            Id = "rcp_" + Guid.NewGuid().ToString("N")[..14],
            PoId = po.Id,
            ProjectId = projectId,
            GateKeeperUserId = actor.UserId,
            GrnNumber = $"GRN-{now:yyyyMMdd}-{grnCount + 1:000}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
            ReceivedDate = DateOnly.FromDateTime(now.UtcDateTime),
            DeliveryNoteNo = input.DeliveryNoteNo.Trim(),
            VehicleNo = string.IsNullOrWhiteSpace(input.VehicleNo) ? "WP-NA-0001" : input.VehicleNo.Trim(),
            ItemsReceived = JsonSerializer.Serialize(new
            {
                acceptedQty = input.AcceptedQty,
                damagedQty = input.DamagedQty,
                rejectedQty = input.RejectedQty,
                materialName = "Delivered Material"
            }, Json),
            ConditionStatus = isDisputed ? "Discrepancy" : "Good",
            DeliverySlipPhotoUrl = input.PhotoUrls?.FirstOrDefault() ?? "/assets/images/receipt-proof.png",
            DiscrepanciesNote = input.Notes?.Trim(),
            CreatedAt = now
        };
        db.Set<MaterialReceipt>().Add(grn);

        decimal ordered = 1m;
        try
        {
            using var pdoc = JsonDocument.Parse(po.Items);
            if (pdoc.RootElement.ValueKind == JsonValueKind.Array && pdoc.RootElement.GetArrayLength() > 0 && pdoc.RootElement[0].TryGetProperty("orderedQty", out var oq) && oq.TryGetDecimal(out var oqd))
                ordered = oqd;
        }
        catch (JsonException) { }

        po.Status = input.AcceptedQty >= ordered ? "Delivered" : "PartiallyDelivered";
        if (po.Status == "Delivered")
        {
            var reqRow = await db.Set<MaterialRequest>().FirstOrDefaultAsync(r => r.Id == po.MaterialRequestId, ct);
            if (reqRow is not null) reqRow.Status = "Fulfilled";
        }

        await db.SaveChangesAsync(ct);
        var users = await db.Users.AsNoTracking().Where(u => u.Id == actor.UserId).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return Results.Created($"/v1/contractor/projects/{projectId}/procurement/receipts/{grn.Id}",
            ContractorOperationsEndpoints.MapMaterialReceiptDto(grn, new Dictionary<string, ExternalPurchaseOrder> { [po.Id] = po }, users));
    }

    private static async Task<IResult> ResolveGrnDiscrepancy(string projectId, string receiptId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();

        var grn = await db.Set<MaterialReceipt>().FirstOrDefaultAsync(r => r.Id == receiptId && r.ProjectId == projectId, ct);
        if (grn is null) return Results.NotFound();

        var input = await http.Request.ReadFromJsonAsync<ResolveProcurementReceiptInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.ResolutionNotes)) return Results.BadRequest(new { error = "resolutionNotes is required." });

        grn.ReviewStatus = "Resolved";
        grn.ReviewedByPmUserId = actor.UserId;
        grn.DiscrepanciesNote = input.ResolutionNotes.Trim();
        await db.SaveChangesAsync(ct);

        var po = await db.Set<ExternalPurchaseOrder>().AsNoTracking().FirstOrDefaultAsync(p => p.Id == grn.PoId, ct);
        var users = await db.Users.AsNoTracking().Where(u => u.Id == grn.GateKeeperUserId).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var poDict = po is null ? new Dictionary<string, ExternalPurchaseOrder>() : new Dictionary<string, ExternalPurchaseOrder> { [po.Id] = po };
        return Results.Ok(ContractorOperationsEndpoints.MapMaterialReceiptDto(grn, poDict, users));
    }

    private static async Task<IResult> DisputeExternalPayment(string paymentId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;

        var pay = await db.Set<ExternalPaymentRecord>().FirstOrDefaultAsync(p => p.Id == paymentId, ct);
        if (pay is null) return Results.NotFound();
        if (!await db.Projects.AnyAsync(p => p.Id == pay.ProjectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, pay.ProjectId, ct) is { } blocked) return blocked;

        var input = await http.Request.ReadFromJsonAsync<DisputePaymentInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.DisputeNotes)) return Results.BadRequest(new { error = "Dispute notes are required." });

        pay.PmVerificationStatus = "Disputed";
        pay.Notes = input.DisputeNotes.Trim();
        var claim = await db.Set<MilestoneClaim>().FirstOrDefaultAsync(c => c.Id == pay.ClaimId, ct);
        if (claim is not null) claim.Status = "Disputed";
        await db.SaveChangesAsync(ct);
        return Results.Ok(ContractorOperationsEndpoints.MapRemittanceDto(pay));
    }

    private static async Task<IResult> UpdateVariation(string projectId, string variationId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (_, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct, allowDuringHandover: false) is { } blocked) return blocked;

        var row = await db.Set<VariationRequest>().FirstOrDefaultAsync(v => v.Id == variationId && v.ProjectId == projectId, ct);
        if (row is null) return Results.NotFound();
        if (row.Status is not ("Draft" or "Returned" or "RevisionRequested")) return Results.BadRequest(new { error = "Only Draft or Returned variations can be updated." });

        var input = await http.Request.ReadFromJsonAsync<UpdateVariationInput>(ct);
        if (input is null) return Results.BadRequest();
        if (!string.IsNullOrWhiteSpace(input.Title)) row.Title = input.Title.Trim();
        if (input.Justification is not null) row.Description = input.Justification.Trim();
        if (input.CostImpactLkr.HasValue) row.CostImpactMinorUnits = input.CostImpactLkr.Value * 100L;
        if (input.ScheduleDays.HasValue) row.TimeImpactDays = input.ScheduleDays.Value;
        await db.SaveChangesAsync(ct);

        return Results.Ok(ContractorOperationsEndpoints.MapVariationOrderDto(row, []));
    }

    private static async Task<IResult> SubmitVariation(string projectId, string variationId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (_, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct, allowDuringHandover: false) is { } blocked) return blocked;

        var row = await db.Set<VariationRequest>().FirstOrDefaultAsync(v => v.Id == variationId && v.ProjectId == projectId, ct);
        if (row is null) return Results.NotFound();
        if (row.Status is not ("Draft" or "Returned" or "RevisionRequested")) return Results.BadRequest(new { error = "Variation is not in Draft or Returned state." });

        if (row.Status is "Returned" or "RevisionRequested") row.RowVersion++;
        row.Status = "Submitted";
        row.OwnerApprovalStatus = "Pending";
        row.ContractorApprovalStatus = "Approved";
        row.AppliedToContract = false;
        await db.SaveChangesAsync(ct);

        return Results.Ok(ContractorOperationsEndpoints.MapVariationOrderDto(row, []));
    }

    private static async Task<IResult> WithdrawVariation(string projectId, string variationId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (_, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();

        var row = await db.Set<VariationRequest>().FirstOrDefaultAsync(v => v.Id == variationId && v.ProjectId == projectId, ct);
        if (row is null) return Results.NotFound();
        if (row.Status == "Approved") return Results.BadRequest(new { error = "Cannot withdraw an approved variation." });

        row.Status = "Withdrawn";
        row.AppliedToContract = false;
        await db.SaveChangesAsync(ct);
        return Results.Ok(ContractorOperationsEndpoints.MapVariationOrderDto(row, []));
    }

    private static async Task<IResult> ApplyVariationToBaseline(string projectId, string variationId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct);
        if (project is null) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct, allowDuringHandover: false) is { } blocked) return blocked;

        var row = await db.Set<VariationRequest>().FirstOrDefaultAsync(v => v.Id == variationId && v.ProjectId == projectId, ct);
        if (row is null) return Results.NotFound();
        if (row.Status != "Approved") return Results.BadRequest(new { error = "Only Approved variations can apply to baseline." });
        if (row.AppliedToContract && string.Equals(row.ContractorApprovalStatus, "BaselineConfirmed", StringComparison.OrdinalIgnoreCase))
        {
            return Results.Conflict(new { error = "Variation already applied to baseline once." });
        }

        if (row.AppliedToContract)
        {
            row.ContractorApprovalStatus = "BaselineConfirmed";
            row.RowVersion += 1;
            await db.SaveChangesAsync(ct);
            return Results.Ok(ContractorOperationsEndpoints.MapVariationOrderDto(row, []));
        }

        var agreementId = await db.Set<BuildZync.Domain.Modules.Tender.Agreement>()
            .Where(a => a.ProjectId == projectId)
            .Select(a => a.Id)
            .FirstOrDefaultAsync(ct);

        row.AppliedToContract = true;
        row.ContractorApprovalStatus = "BaselineConfirmed";
        row.ApprovedAt ??= DateTimeOffset.UtcNow;
        row.RowVersion += 1;
        project.ApprovedContractMinorUnits += row.CostImpactMinorUnits;

        if (!string.IsNullOrWhiteSpace(agreementId))
        {
            db.Set<ContractAdjustmentEntry>().Add(new ContractAdjustmentEntry
            {
                Id = "cadj_" + Guid.NewGuid().ToString("N")[..14],
                ProjectId = projectId,
                AgreementId = agreementId,
                SourceType = "VariationOrder",
                SourceId = row.Id,
                AmountMinorUnits = row.CostImpactMinorUnits,
                PostedByUserId = actor.UserId,
                PostedAt = DateTimeOffset.UtcNow
            });
        }

        await db.SaveChangesAsync(ct);
        return Results.Ok(ContractorOperationsEndpoints.MapVariationOrderDto(row, []));
    }

    private static async Task<IResult> DeleteVariationDraft(string projectId, string variationId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (_, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();

        var row = await db.Set<VariationRequest>().FirstOrDefaultAsync(v => v.Id == variationId && v.ProjectId == projectId, ct);
        if (row is null) return Results.NotFound();
        if (row.Status != "Draft") return Results.BadRequest(new { error = "Only Draft variations can be discarded." });

        db.Set<VariationRequest>().Remove(row);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> MutateHandoverPackage(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct);
        if (project is null) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct, allowDuringHandover: true) is { } blocked) return blocked;

        var input = await http.Request.ReadFromJsonAsync<UpsertHandoverPackageInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.Action)) return Results.BadRequest();

        var now = DateTimeOffset.UtcNow;
        var handover = await db.Set<DigitalHandover>().FirstOrDefaultAsync(h => h.ProjectId == projectId, ct);
        if (handover is null)
        {
            handover = new DigitalHandover
            {
                Id = "hnd_" + Guid.NewGuid().ToString("N")[..14],
                ProjectId = projectId,
                Status = "Draft",
                PackageVersion = 1,
                HandedOverByPmUserId = actor.UserId,
                CreatedAt = now
            };
            db.Set<DigitalHandover>().Add(handover);
        }

        if (handover.IsFinalLocked || string.Equals(handover.Status, "Accepted", StringComparison.OrdinalIgnoreCase))
        {
            return Results.Conflict(new { errorCode = "HND_FINAL_LOCKED", error = "Accepted handover dossier is immutable." });
        }

        if (string.Equals(input.Action, "publish", StringComparison.OrdinalIgnoreCase))
        {
            if (await db.Set<ProjectTask>().AsNoTracking().AnyAsync(t => t.ProjectId == projectId && (t.OwnerIssueStatus == "Flagged" || t.OwnerIssueStatus == "Open"), ct))
            {
                return Results.Conflict(new { errorCode = "HND_OPEN_ISSUES_REMAIN", error = "Cannot publish handover while Owner-flagged defects remain unresolved." });
            }
            handover.Status = "Submitted";
            handover.SubmittedAt = now;
            if (string.Equals(project.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
            {
                project.Status = "HANDOVER";
                project.UpdatedAt = now;
            }
        }
        else if (string.Equals(input.Action, "openCorrection", StringComparison.OrdinalIgnoreCase)
                 || string.Equals(input.Action, "startCorrection", StringComparison.OrdinalIgnoreCase))
        {
            if (!handover.Status.Equals("ReturnedForRectification", StringComparison.OrdinalIgnoreCase)
                && !handover.Status.Equals("Returned", StringComparison.OrdinalIgnoreCase))
            {
                return Results.Conflict(new { errorCode = "HND_INVALID_STATE", error = "Correction draft can only be opened after Owner returns the package." });
            }
            handover.Status = "Draft";
            handover.ReturnReason = null;
            handover.PackageVersion = Math.Max(1, handover.PackageVersion) + 1;
        }

        db.Set<HandoverEvent>().Add(new HandoverEvent
        {
            Id = "hev_" + Guid.NewGuid().ToString("N")[..14],
            HandoverId = handover.Id,
            ProjectId = projectId,
            EventType = input.Notes?.StartsWith("{") == true ? "PackageMetadataSnapshot" : $"Handover:{input.Action}",
            ActorUserId = actor.UserId,
            Reason = input.Notes,
            OccurredAt = now
        });

        await db.SaveChangesAsync(ct);
        var packages = await ContractorOperationsEndpoints.BuildHandoverPackagesAsync(db, projectId, handover, ct);
        return Results.Ok(new { handover, packages });
    }
}
