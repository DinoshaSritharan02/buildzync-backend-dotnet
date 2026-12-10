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
using BuildZync.Domain.Modules.Shared;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Workforce;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using CommercialMilestoneClaim = BuildZync.Domain.Modules.Commercial.MilestoneClaim;

namespace BuildZync.Api.Endpoints.Tender;

public sealed record CreateWbsMilestoneInput(string Title, string? PhaseName = null, string? TargetCompletionDate = null);
public sealed record UpdateWbsMilestoneInput(string Title, string? PhaseName = null, string? TargetCompletionDate = null);
public sealed record CreateWbsTaskInput(string MilestoneId, string Title, string? Description = null, string? AssignedSupervisorId = null, string? AssigneeName = null, string? DueDate = null, string? InstructionText = null, bool IsRectificationTask = false, string? ParentTaskId = null);
public sealed record UpdateWbsTaskInput(string Title, string? Description = null, string? AssignedSupervisorId = null, string? DueDate = null, string? InstructionText = null);
public sealed record TaskReturnInput(string Reason);
public sealed record TaskRectifyInput(string Title, string InstructionText);
public sealed record UploadProjectDocumentInput(string? DocId = null, string? Title = null, string Category = "Architectural", string Revision = "v1.0", string FileName = "document.pdf", long? FileSizeBytes = null, string? FileMimeType = null, string? FileUrl = null, bool RequiresAcknowledgement = false, bool PublishImmediately = false, string? FileAssetId = null);
public sealed record TechCheckDocumentInput(string? Outcome = null);
public sealed record WithdrawDocumentInput(string? Reason = null);
public sealed record PostDocumentNoteInput(string Text, string? Revision = null);
public sealed record CreateProcurementRequestInput(string MaterialName, string? Specification = null, string? Unit = null, decimal RequestedQty = 1m, string? NeedByDate = null, string? TaskId = null, bool RequiresOwnerSelection = false);
public sealed record ReviewProcurementRequestInput(string Decision, string? RejectionReason = null, string? Notes = null);
public sealed record CreateBrandDecisionOptionInput(string OptionName, string Brand, long UnitCostImpactLkr = 0L, string? SupplierName = null, string? ImageUrl = null, string? Description = null, bool IsRecommended = false);
public sealed record CreateOwnerBrandDecisionInput(string Title, string? Description = null, string? Category = "MaterialSpec", string? MaterialRequestId = null, string? MilestoneId = null, string? DueDate = null, CreateBrandDecisionOptionInput[]? Options = null);
public sealed record CreateMaterialAdvanceInput(long AmountLkr, string? Title = null, string? Notes = null);
public sealed record DisbursePoInput(string? PaymentMode = "BankTransfer", string? PaymentRef = null, string? PaymentDate = null, string? Notes = null, string? ReceiptUrl = null, string? ReceiptFileAssetId = null);
public sealed record IssueProcurementPoInput(string? MaterialRequestId = null, string VendorId = "", string? VendorName = null, string MaterialName = "", string? Specification = null, string? Unit = null, decimal OrderedQty = 1m, decimal UnitPriceLkr = 1m, string? ExpectedDeliveryDate = null, string? MilestoneId = null);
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
        group.MapPatch("/v1/contractor/projects/{projectId}/milestones/{milestoneId}", UpdateMilestone);
        group.MapPost("/v1/contractor/projects/{projectId}/tasks", CreateTask);
        group.MapPatch("/v1/contractor/projects/{projectId}/tasks/{taskId}", UpdateTask);
        group.MapPost("/v1/contractor/projects/{projectId}/wbs/tasks/{taskId}/publish", PublishTaskToOwner);
        group.MapPost("/v1/contractor/projects/{projectId}/wbs/tasks/{taskId}/return", ReturnTaskForCorrection);
        group.MapPost("/v1/contractor/projects/{projectId}/wbs/tasks/{taskId}/rectify", DispatchRectificationTask);

        group.MapPost("/v1/contractor/projects/{projectId}/documents/upload", UploadDocumentRevision);
        group.MapPost("/v1/contractor/projects/{projectId}/documents/{docId}/revisions/{revId}/tech-check", TechCheckRevision);
        group.MapPost("/v1/contractor/projects/{projectId}/documents/{docId}/revisions/{revId}/publish", PublishDocumentRevision);
        group.MapPost("/v1/contractor/projects/{projectId}/documents/{docId}/revisions/{revId}/withdraw", WithdrawDocumentRevision);
        group.MapPost("/v1/contractor/projects/{projectId}/documents/{docId}/notes", PostDocumentNote);

        group.MapPost("/v1/contractor/projects/{projectId}/procurement/requests", CreateMaterialRequest);
        group.MapPost("/v1/contractor/projects/{projectId}/procurement/requests/{requestId}/review", ReviewMaterialRequest);
        group.MapPost("/v1/contractor/projects/{projectId}/procurement/requests/{requestId}/advance-claim", CreateMaterialAdvanceClaim);
        group.MapPost("/v1/contractor/projects/{projectId}/decisions", CreateOwnerBrandDecision);
        group.MapPost("/v1/contractor/projects/{projectId}/procurement/purchase-orders", IssuePurchaseOrder);
        group.MapPatch("/v1/contractor/projects/{projectId}/procurement/purchase-orders/{poId}", UpdatePurchaseOrder);
        group.MapPost("/v1/contractor/projects/{projectId}/procurement/purchase-orders/{poId}/disburse", DisbursePurchaseOrder);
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

        string? assigneeId = await ResolveAssigneeIdAsync(db, orgId!, projectId, input.AssignedSupervisorId, ct);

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
        await EnsureSupervisorProjectAccessForTaskAsync(db, orgId!, projectId, actor.UserId, assigneeId, now, ct);

        var directiveText = string.IsNullOrWhiteSpace(input.InstructionText) ? null : input.InstructionText.Trim();
        var directivesByTaskId = new Dictionary<string, string>(StringComparer.Ordinal);
        if (directiveText is not null)
        {
            db.Set<TaskStateEvent>().Add(new TaskStateEvent
            {
                Id = "tse_" + Guid.NewGuid().ToString("N")[..14],
                TaskId = task.Id,
                ProjectId = projectId,
                EventType = "DirectiveIssued",
                FromState = task.Status,
                ToState = task.Status,
                ActorUserId = actor.UserId,
                Reason = directiveText,
                OccurredAt = now
            });
            directivesByTaskId[task.Id] = directiveText;
        }
        await db.SaveChangesAsync(ct);

        var (users, profiles, fallbackProfile) = await ContractorOperationsEndpoints.LoadTaskAssigneeProfilesAsync(
            db, http, projectId, [assigneeId], ct);
        return Results.Created($"/v1/contractor/projects/{projectId}/tasks/{task.Id}", ContractorOperationsEndpoints.MapProjectTaskPublic(task, users, directivesByTaskId, profiles, fallbackProfile));
    }

    private static bool IsMilestonePendingForEdit(Milestone ms) =>
        !ms.IsLocked
        && (string.Equals(ms.Status, "Pending", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ms.Status, "Planned", StringComparison.OrdinalIgnoreCase));

    private static bool IsTaskPendingForEdit(ProjectTask t) =>
        (string.Equals(t.Status, "NotStarted", StringComparison.OrdinalIgnoreCase)
         || string.Equals(t.Status, "Pending", StringComparison.OrdinalIgnoreCase))
        && t.CompletionPct == 0
        && !t.PublishedToOwner
        && !t.OwnerAccepted
        && t.ActualStartDate is null
        && !t.SupervisorSignedOff;

    private static async Task<string?> ResolveAssigneeIdAsync(
        BuildZyncDbContext db,
        string orgId,
        string projectId,
        string? assignedSupervisorId,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(assignedSupervisorId))
        {
            return null;
        }

        var candidateId = assignedSupervisorId.Trim();
        var userExists = await db.Users.AnyAsync(
            u => u.Id == candidateId
                 && (u.OrganisationId == orgId
                     || db.Set<OrganisationMembership>().Any(m =>
                         m.OrgId == orgId && m.UserId == u.Id && m.Status == "Active" && m.RevokedAt == null)),
            ct);
        if (userExists)
        {
            return candidateId;
        }

        var invitation = await db.Set<StaffInvitation>()
            .FirstOrDefaultAsync(inv => inv.Id == candidateId && inv.OrgId == orgId, ct);
        if (invitation is null)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(invitation.AcceptedUserId))
        {
            return invitation.AcceptedUserId;
        }

        var normalizedEmail = (invitation.Email ?? string.Empty).Trim().ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(normalizedEmail))
        {
            var matchingUserId = await db.Users.AsNoTracking()
                .Where(u => u.Email.ToLower() == normalizedEmail && u.OrganisationId == orgId)
                .Select(u => u.Id)
                .FirstOrDefaultAsync(ct);
            if (!string.IsNullOrWhiteSpace(matchingUserId))
            {
                invitation.AcceptedUserId = matchingUserId;
                invitation.Status = "Accepted";
                invitation.AcceptedAt ??= DateTimeOffset.UtcNow;
                return matchingUserId;
            }
        }

        var pendingProjectIds = StaffInvitation.ParseAssignedProjectIds(invitation.AssignedProjectIdsJson).ToList();
        if (!pendingProjectIds.Contains(projectId, StringComparer.Ordinal))
        {
            pendingProjectIds.Add(projectId);
            invitation.AssignedProjectIdsJson = StaffInvitation.SerializeAssignedProjectIds(pendingProjectIds);
        }
        return null;
    }

    private static async Task EnsureSupervisorProjectAccessForTaskAsync(
        BuildZyncDbContext db,
        string orgId,
        string projectId,
        string pmUserId,
        string? assigneeUserId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(assigneeUserId))
        {
            return;
        }

        var assignee = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == assigneeUserId, ct);
        if (assignee is null
            || (assignee.AccountCategory != AccountCategories.SiteSupervisor
                && !string.Equals(assignee.AccountCategory, "SiteEngineer", StringComparison.Ordinal)))
        {
            return;
        }

        var hasStaffGrant = await db.Set<StaffAssignment>()
            .AnyAsync(a => a.ProjectId == projectId && a.UserId == assignee.Id && a.IsActive && a.RevokedAt == null, ct);
        if (!hasStaffGrant)
        {
            db.Set<StaffAssignment>().Add(new StaffAssignment
            {
                Id = "asg_" + Guid.NewGuid().ToString("N")[..14],
                OrgId = orgId,
                UserId = assignee.Id,
                ProjectId = projectId,
                AssignedRole = assignee.AccountCategory,
                AssignedByUserId = pmUserId,
                IsActive = true,
                AssignedAt = now
            });
        }

        var hasMembership = await db.Set<BuildZync.Domain.Modules.Projects.ProjectMembership>()
            .AnyAsync(m => m.ProjectId == projectId && m.UserId == assignee.Id && m.Status == "Active", ct);
        if (!hasMembership)
        {
            db.Set<BuildZync.Domain.Modules.Projects.ProjectMembership>().Add(
                new BuildZync.Domain.Modules.Projects.ProjectMembership
                {
                    Id = "pmm_" + Guid.NewGuid().ToString("N")[..14],
                    ProjectId = projectId,
                    UserId = assignee.Id,
                    OrgId = orgId,
                    Role = assignee.AccountCategory,
                    Status = "Active",
                    StartsAt = now,
                    CreatedAt = now
                });
        }
    }

    private static async Task<IResult> UpdateMilestone(
        string projectId,
        string milestoneId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct, allowDuringHandover: false) is { } blocked) return blocked;

        var ms = await db.Set<Milestone>().FirstOrDefaultAsync(m => m.Id == milestoneId && m.ProjectId == projectId, ct);
        if (ms is null) return Results.NotFound();

        var msTasks = await db.Set<ProjectTask>().AsNoTracking()
            .Where(t => t.ProjectId == projectId && t.MilestoneId == ms.Id)
            .ToListAsync(ct);
        if (!IsMilestonePendingForEdit(ms) || msTasks.Any(t => !IsTaskPendingForEdit(t)))
        {
            return Results.Conflict(new
            {
                errorCode = "MILESTONE_EDIT_LOCKED",
                error = "Milestones can only be edited while in Pending status before work starts."
            });
        }

        var input = await http.Request.ReadFromJsonAsync<UpdateWbsMilestoneInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.Title))
        {
            return Results.BadRequest(new { error = "Milestone title is required." });
        }

        ms.Title = input.Title.Trim();
        if (!string.IsNullOrWhiteSpace(input.TargetCompletionDate) && DateOnly.TryParse(input.TargetCompletionDate, out var td))
        {
            ms.TargetDate = td;
        }
        ms.RowVersion += 1;
        await db.SaveChangesAsync(ct);

        var assigneeIds = msTasks
            .Select(t => t.AssignedToUserId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Cast<string>()
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var users = assigneeIds.Length == 0
            ? new Dictionary<string, string>()
            : await db.Users.AsNoTracking()
                .Where(u => assigneeIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        return Results.Ok(new
        {
            id = ms.Id,
            projectId = ms.ProjectId,
            title = ms.Title,
            phaseName = string.IsNullOrWhiteSpace(input.PhaseName) ? ms.Title : input.PhaseName.Trim(),
            orderIndex = ms.SequenceOrder,
            targetCompletionDate = ms.TargetDate.ToString("yyyy-MM-dd"),
            percentComplete = 0,
            status = ms.Status,
            tasks = msTasks.Select(t => ContractorOperationsEndpoints.MapProjectTaskPublic(t, users)).ToArray()
        });
    }

    private static async Task<IResult> UpdateTask(
        string projectId,
        string taskId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null || string.IsNullOrWhiteSpace(orgId)) return error ?? Results.Forbid();
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var task = await db.Set<ProjectTask>().FirstOrDefaultAsync(t => t.Id == taskId && t.ProjectId == projectId, ct);
        if (task is null) return Results.NotFound();

        if (!IsTaskPendingForEdit(task))
        {
            return Results.Conflict(new
            {
                errorCode = "TASK_EDIT_LOCKED",
                error = "Tasks can only be edited while Pending before work starts."
            });
        }

        var input = await http.Request.ReadFromJsonAsync<UpdateWbsTaskInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.Title))
        {
            return Results.BadRequest(new { error = "Task title is required." });
        }

        task.Title = input.Title.Trim();
        if (input.Description is not null)
        {
            task.Description = string.IsNullOrWhiteSpace(input.Description) ? task.Title : input.Description.Trim();
        }
        if (input.AssignedSupervisorId is not null)
        {
            task.AssignedToUserId = string.IsNullOrWhiteSpace(input.AssignedSupervisorId)
                ? null
                : await ResolveAssigneeIdAsync(db, orgId, projectId, input.AssignedSupervisorId, ct) ?? task.AssignedToUserId;
        }
        if (!string.IsNullOrWhiteSpace(input.DueDate) && DateOnly.TryParse(input.DueDate, out var dd))
        {
            task.PlannedEndDate = dd;
        }
        task.UpdatedAt = DateTimeOffset.UtcNow;
        task.RowVersion += 1;
        await EnsureSupervisorProjectAccessForTaskAsync(db, orgId, projectId, actor.UserId, task.AssignedToUserId, task.UpdatedAt, ct);
        if (!string.IsNullOrWhiteSpace(input.InstructionText))
        {
            db.Set<TaskStateEvent>().Add(new TaskStateEvent
            {
                Id = "tse_" + Guid.NewGuid().ToString("N")[..14],
                TaskId = task.Id,
                ProjectId = projectId,
                EventType = "DirectiveIssued",
                FromState = task.Status,
                ToState = task.Status,
                ActorUserId = actor.UserId,
                Reason = input.InstructionText.Trim(),
                OccurredAt = task.UpdatedAt
            });
        }
        await db.SaveChangesAsync(ct);

        var (users, profiles, fallbackProfile) = await ContractorOperationsEndpoints.LoadTaskAssigneeProfilesAsync(
            db, http, projectId, [task.AssignedToUserId], ct);
        var directivesByTaskId = await ContractorOperationsEndpoints.LoadTaskDirectivesAsync(db, projectId, ct);
        return Results.Ok(ContractorOperationsEndpoints.MapProjectTaskPublic(task, users, directivesByTaskId, profiles, fallbackProfile));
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

        await OwnerWorkspaceEndpoints.SyncMilestoneStatusFromTasksAsync(db, projectId, task.MilestoneId, now, ct);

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
        var (users, profiles, fallbackProfile) = await ContractorOperationsEndpoints.LoadTaskAssigneeProfilesAsync(
            db, http, projectId, [task.AssignedToUserId], ct);
        return Results.Ok(ContractorOperationsEndpoints.MapProjectTaskPublic(task, users, null, profiles, fallbackProfile));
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
        var (users, profiles, fallbackProfile) = await ContractorOperationsEndpoints.LoadTaskAssigneeProfilesAsync(
            db, http, projectId, [task.AssignedToUserId], ct);
        return Results.Ok(ContractorOperationsEndpoints.MapProjectTaskPublic(task, users, null, profiles, fallbackProfile));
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
        await EnsureSupervisorProjectAccessForTaskAsync(db, orgId!, projectId, actor.UserId, rect.AssignedToUserId, now, ct);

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

        if (!string.IsNullOrWhiteSpace(input.InstructionText))
        {
            db.Set<TaskStateEvent>().Add(new TaskStateEvent
            {
                Id = "tse_" + Guid.NewGuid().ToString("N")[..14],
                TaskId = rect.Id,
                ProjectId = projectId,
                EventType = "DirectiveIssued",
                FromState = rect.Status,
                ToState = rect.Status,
                ActorUserId = actor.UserId,
                Reason = input.InstructionText.Trim(),
                OccurredAt = now
            });
        }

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
            SelectionStatus = input.RequiresOwnerSelection ? "PendingCuration" : "NotRequired",
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Set<MaterialRequest>().Add(reqRow);
        await db.SaveChangesAsync(ct);

        var users = await db.Users.AsNoTracking().Where(u => u.Id == actor.UserId).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var taskDict = await db.Set<ProjectTask>().AsNoTracking().Where(t => t.Id == reqRow.TaskId).ToDictionaryAsync(t => t.Id, ct);
        var milestoneDict = await db.Set<Milestone>().AsNoTracking().Where(m => m.ProjectId == projectId).ToDictionaryAsync(m => m.Id, m => m.Title, ct);
        return Results.Created($"/v1/contractor/projects/{projectId}/procurement/requests/{reqRow.Id}", ContractorOperationsEndpoints.MapMaterialRequestDto(reqRow, users, taskDict, milestoneDict));
    }

    private static async Task<IResult> IssuePurchaseOrder(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null || string.IsNullOrWhiteSpace(orgId)) return error ?? Results.Forbid();
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var input = await http.Request.ReadFromJsonAsync<IssueProcurementPoInput>(ct);
        if (input is null
            || input.OrderedQty <= 0
            || input.UnitPriceLkr <= 0
            || string.IsNullOrWhiteSpace(input.MaterialName)
            || (string.IsNullOrWhiteSpace(input.VendorId) && string.IsNullOrWhiteSpace(input.VendorName)))
        {
            return Results.BadRequest(new { error = "Valid vendor, materialName, orderedQty, and unitPriceLkr are required." });
        }

        var trimmedVendorName = input.VendorName?.Trim();
        var vendor = await db.Set<ExternalVendor>().FirstOrDefaultAsync(
            v => v.OrgId == orgId &&
                ((!string.IsNullOrWhiteSpace(input.VendorId) && v.Id == input.VendorId) ||
                 (!string.IsNullOrWhiteSpace(trimmedVendorName) && v.VendorName.ToLower() == trimmedVendorName.ToLower())),
            ct);
        if (vendor is null)
        {
            vendor = new ExternalVendor
            {
                Id = "ven_" + Guid.NewGuid().ToString("N")[..14],
                OrgId = orgId,
                VendorName = string.IsNullOrWhiteSpace(trimmedVendorName) ? "Approved External Supplier" : trimmedVendorName,
                ContactPerson = "Sales Desk",
                Phone = "+94 11 200 0000",
                Address = "Colombo",
                Category = "Materials",
                CreatedAt = DateTimeOffset.UtcNow
            };
            db.Set<ExternalVendor>().Add(vendor);
        }

        MaterialRequest? reqRow = null;
        string? resolvedMilestoneId = !string.IsNullOrWhiteSpace(input.MilestoneId)
            && await db.Set<Milestone>().AsNoTracking().AnyAsync(m => m.Id == input.MilestoneId && m.ProjectId == projectId, ct)
            ? input.MilestoneId
            : null;
        string? linkedVariationId = null;

        if (!string.IsNullOrWhiteSpace(input.MaterialRequestId))
        {
            reqRow = await db.Set<MaterialRequest>().FirstOrDefaultAsync(r => r.Id == input.MaterialRequestId && r.ProjectId == projectId, ct);
            if (reqRow is not null)
            {
                if (reqRow.RequiresOwnerSelection
                    && reqRow.SelectionStatus is not ("OwnerSelected" or "OwnerConfirmed"))
                {
                    return Results.Conflict(new
                    {
                        error = "Owner brand/specification choice must be selected and confirmed on the Mobile App before issuing a Purchase Order for this requisition."
                    });
                }

                if (!reqRow.RequiresOwnerSelection)
                {
                    if (string.IsNullOrWhiteSpace(reqRow.LinkedClaimId))
                    {
                        return Results.Conflict(new
                        {
                            error = "Request full payment from the Project Owner first before issuing a Purchase Order for Standard Raw Material."
                        });
                    }

                    var claimStatus = await db.Set<MilestoneClaim>().AsNoTracking()
                        .Where(c => c.Id == reqRow.LinkedClaimId)
                        .Select(c => c.Status)
                        .FirstOrDefaultAsync(ct);

                    if (!string.Equals(claimStatus, "PaidAcknowledged", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(claimStatus, "Paid", StringComparison.OrdinalIgnoreCase))
                    {
                        return Results.Conflict(new
                        {
                            error = "Owner must accept & pay the Full Material Payment request (with receipt) and Contractor PM must acknowledge receipt before issuing a Purchase Order."
                        });
                    }
                }
                else if (!string.IsNullOrWhiteSpace(reqRow.LinkedClaimId))
                {
                    var claimStatus = await db.Set<MilestoneClaim>().AsNoTracking()
                        .Where(c => c.Id == reqRow.LinkedClaimId)
                        .Select(c => c.Status)
                        .FirstOrDefaultAsync(ct);

                    if (!string.Equals(claimStatus, "PaidAcknowledged", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(claimStatus, "Paid", StringComparison.OrdinalIgnoreCase))
                    {
                        return Results.Conflict(new
                        {
                            error = "Owner must pay the linked Full Material Payment claim and Contractor PM must acknowledge receipt before issuing a Purchase Order."
                        });
                    }
                }
                if (resolvedMilestoneId is null)
                {
                    resolvedMilestoneId = await db.Set<ProjectTask>().AsNoTracking()
                        .Where(t => t.Id == reqRow.TaskId)
                        .Select(t => t.MilestoneId)
                        .FirstOrDefaultAsync(ct);
                }
                if (!string.IsNullOrWhiteSpace(reqRow.LinkedDecisionId))
                {
                    var marker = $"[FinishDecision:{reqRow.LinkedDecisionId}]";
                    linkedVariationId = await db.Set<VariationRequest>().AsNoTracking()
                        .Where(v => v.ProjectId == projectId && v.Description.Contains(marker))
                        .Select(v => v.Id)
                        .FirstOrDefaultAsync(ct);
                }
            }
        }
        if (reqRow is null)
        {
            var firstTask = await db.Set<ProjectTask>().AsNoTracking().FirstOrDefaultAsync(t => t.ProjectId == projectId, ct);
            var taskId = firstTask?.Id;
            resolvedMilestoneId ??= firstTask?.MilestoneId;
            if (string.IsNullOrWhiteSpace(taskId))
            {
                var wp = await EnsureWorkPackageAsync(projectId, db, ct);
                var ms = await db.Set<Milestone>().AsNoTracking().FirstOrDefaultAsync(m => m.ProjectId == projectId, ct);
                if (ms is null)
                {
                    ms = new Milestone { Id = "ms_" + Guid.NewGuid().ToString("N")[..14], ProjectId = projectId, WorkPackageId = wp.Id, Title = "Site Procurement", SequenceOrder = 1, WeightPercentage = 100m, TargetDate = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(3)), Status = "InProgress", CreatedAt = DateTimeOffset.UtcNow };
                    db.Set<Milestone>().Add(ms);
                }
                resolvedMilestoneId ??= ms.Id;
                var t = new ProjectTask { Id = "tsk_" + Guid.NewGuid().ToString("N")[..14], ProjectId = projectId, MilestoneId = ms.Id, WorkPackageId = wp.Id, TaskCode = "TSK-PO", Title = "Procurement Task", Status = "InProgress", PlannedStartDate = DateOnly.FromDateTime(DateTime.UtcNow), PlannedEndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)), CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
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
            MilestoneId = resolvedMilestoneId,
            LinkedVariationId = linkedVariationId,
            Items = JsonSerializer.Serialize(new[]
            {
                new { materialName = input.MaterialName.Trim(), specification = input.Specification?.Trim(), unit = input.Unit?.Trim() ?? "Units", orderedQty = input.OrderedQty }
            }, Json),
            TotalAmountMinorUnits = totalMinor,
            Status = "IssuedExternal",
            PaymentStatus = "PendingDisbursement",
            ExpectedDeliveryDate = DateOnly.TryParse(input.ExpectedDeliveryDate, out var edd) ? edd : DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)),
            IssuedByUserId = actor.UserId,
            IssuedAt = now,
            CreatedAt = now
        };
        db.Set<ExternalPurchaseOrder>().Add(po);
        await db.SaveChangesAsync(ct);

        var users = await db.Users.AsNoTracking().Where(u => u.Id == actor.UserId).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var msDict = await db.Set<Milestone>().AsNoTracking().Where(m => m.ProjectId == projectId).ToDictionaryAsync(m => m.Id, m => m.Title, ct);
        return Results.Created($"/v1/contractor/projects/{projectId}/procurement/purchase-orders/{po.Id}",
            ContractorOperationsEndpoints.MapPurchaseOrderDto(po, new Dictionary<string, string> { [vendor.Id] = vendor.VendorName }, users, [], false, msDict));
    }

    private static async Task<IResult> UpdatePurchaseOrder(string projectId, string poId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;
        if (string.IsNullOrWhiteSpace(orgId)) return Results.Forbid();
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var po = await db.Set<ExternalPurchaseOrder>().FirstOrDefaultAsync(p => p.Id == poId && p.ProjectId == projectId, ct);
        if (po is null) return Results.NotFound();

        var hasReceipts = await db.Set<MaterialReceipt>().AsNoTracking().AnyAsync(r => r.PoId == poId, ct);
        if (hasReceipts || !string.Equals(po.Status, "IssuedExternal", StringComparison.OrdinalIgnoreCase)
            || string.Equals(po.PaymentStatus, "PaidDisbursed", StringComparison.OrdinalIgnoreCase))
        {
            return Results.Conflict(new { error = "Purchase Order cannot be edited after gate delivery or supplier payment has been recorded." });
        }

        var input = await http.Request.ReadFromJsonAsync<IssueProcurementPoInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.MaterialName) || input.OrderedQty <= 0 || input.UnitPriceLkr <= 0)
        {
            return Results.BadRequest(new { error = "materialName, orderedQty > 0, and unitPriceLkr > 0 are required." });
        }

        var vendor = !string.IsNullOrWhiteSpace(input.VendorId) && input.VendorId != "__custom__"
            ? await db.Set<ExternalVendor>().FirstOrDefaultAsync(v => v.Id == input.VendorId && v.OrgId == orgId, ct)
            : null;
        if (vendor is null && !string.IsNullOrWhiteSpace(input.VendorName))
        {
            var trimmedVendor = input.VendorName.Trim();
            vendor = await db.Set<ExternalVendor>().FirstOrDefaultAsync(
                v => v.OrgId == orgId && v.VendorName.ToLower() == trimmedVendor.ToLower(), ct);
            if (vendor is null)
            {
                vendor = new ExternalVendor
                {
                    Id = "ven_" + Guid.NewGuid().ToString("N")[..14],
                    OrgId = orgId,
                    VendorName = trimmedVendor,
                    ContactPerson = "Sales Desk",
                    Phone = "+94 11 200 0000",
                    Address = "Colombo",
                    Category = "Materials",
                    CreatedAt = DateTimeOffset.UtcNow
                };
                db.Set<ExternalVendor>().Add(vendor);
            }
        }
        if (vendor is not null)
        {
            po.VendorId = vendor.Id;
        }

        po.Items = JsonSerializer.Serialize(new[]
        {
            new
            {
                materialName = input.MaterialName.Trim(),
                specification = input.Specification?.Trim(),
                unit = string.IsNullOrWhiteSpace(input.Unit) ? "Units" : input.Unit.Trim(),
                orderedQty = input.OrderedQty
            }
        }, Json);
        po.TotalAmountMinorUnits = (long)Math.Round(input.OrderedQty * input.UnitPriceLkr * 100m);
        if (DateOnly.TryParse(input.ExpectedDeliveryDate, out var edd))
        {
            po.ExpectedDeliveryDate = edd;
        }

        await db.SaveChangesAsync(ct);

        var vendorLookup = await db.Set<ExternalVendor>().AsNoTracking()
            .Where(v => v.Id == po.VendorId)
            .ToDictionaryAsync(v => v.Id, v => v.VendorName, ct);
        var users = await db.Users.AsNoTracking()
            .Where(u => u.Id == po.IssuedByUserId)
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var msDict = await db.Set<Milestone>().AsNoTracking()
            .Where(m => m.ProjectId == projectId)
            .ToDictionaryAsync(m => m.Id, m => m.Title, ct);
        return Results.Ok(ContractorOperationsEndpoints.MapPurchaseOrderDto(po, vendorLookup, users, [], false, msDict));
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
        if (input.AcceptedQty < 0 || input.DamagedQty < 0 || input.RejectedQty < 0 || (input.AcceptedQty + input.DamagedQty + input.RejectedQty) <= 0)
        {
            return Results.BadRequest(new { error = "Enter valid non-negative quantities with a positive total inspected quantity." });
        }

        var po = await db.Set<ExternalPurchaseOrder>().FirstOrDefaultAsync(p => p.Id == input.PoId && p.ProjectId == projectId, ct);
        if (po is null) return Results.NotFound();
        if (po.Status is "Closed" or "Cancelled" or "Delivered")
        {
            return Results.Conflict(new { error = $"Purchase Order '{po.PoNumber}' is already {po.Status} and cannot accept additional gate receipts." });
        }

        decimal ordered = 1m;
        string poMatName = "Construction Material";
        try
        {
            using var pdoc = JsonDocument.Parse(po.Items);
            if (pdoc.RootElement.ValueKind == JsonValueKind.Array && pdoc.RootElement.GetArrayLength() > 0)
            {
                var firstItem = pdoc.RootElement[0];
                if (firstItem.TryGetProperty("orderedQty", out var oq) && oq.TryGetDecimal(out var oqd)) ordered = oqd;
                if (firstItem.TryGetProperty("materialName", out var mn) && !string.IsNullOrWhiteSpace(mn.GetString()))
                    poMatName = mn.GetString()!;
            }
        }
        catch (JsonException) { }

        var existingReceipts = await db.Set<MaterialReceipt>().AsNoTracking()
            .Where(r => r.PoId == po.Id && r.ProjectId == projectId)
            .ToListAsync(ct);
        decimal previousAccepted = 0m;
        foreach (var prev in existingReceipts)
        {
            try
            {
                using var rdoc = JsonDocument.Parse(prev.ItemsReceived);
                if (rdoc.RootElement.TryGetProperty("acceptedQty", out var aq) && aq.TryGetDecimal(out var aqd))
                    previousAccepted += aqd;
            }
            catch (JsonException) { }
        }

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
                materialName = poMatName
            }, Json),
            ConditionStatus = isDisputed ? "Discrepancy" : "Good",
            DeliverySlipPhotoUrl = input.PhotoUrls?.FirstOrDefault() ?? "/assets/images/receipt-proof.png",
            DiscrepanciesNote = input.Notes?.Trim(),
            CreatedAt = now
        };
        db.Set<MaterialReceipt>().Add(grn);

        var cumulativeAccepted = previousAccepted + input.AcceptedQty;
        po.Status = cumulativeAccepted >= ordered ? "Delivered" : "PartiallyDelivered";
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

    private static async Task<IResult> ReviewMaterialRequest(string projectId, string requestId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var input = await http.Request.ReadFromJsonAsync<ReviewProcurementRequestInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.Decision))
            return Results.BadRequest(new { error = "decision is required (ApproveForQuote or Reject)." });

        var reqRow = await db.Set<MaterialRequest>().FirstOrDefaultAsync(r => r.Id == requestId && r.ProjectId == projectId, ct);
        if (reqRow is null) return Results.NotFound();

        if (string.Equals(input.Decision, "Reject", StringComparison.OrdinalIgnoreCase))
        {
            if (reqRow.Status is "Ordered" or "Fulfilled")
            {
                return Results.Conflict(new { error = "Cannot reject a requisition after a Purchase Order has been issued." });
            }

            var reason = (input.RejectionReason ?? input.Notes ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(reason))
                return Results.BadRequest(new { error = "Rejection reason is mandatory when rejecting a material requisition." });

            if (!string.IsNullOrWhiteSpace(reqRow.LinkedClaimId))
            {
                var linkedClaim = await db.Set<CommercialMilestoneClaim>()
                    .FirstOrDefaultAsync(c => c.Id == reqRow.LinkedClaimId && c.ProjectId == projectId, ct);
                if (linkedClaim is not null)
                {
                    if (linkedClaim.Status is "Approved" or "PaidAcknowledged" or "Paid" or "Disputed")
                    {
                        return Results.Conflict(new { error = "Cannot reject a requisition after its Owner payment claim has been approved or paid." });
                    }
                    if (!string.Equals(linkedClaim.Status, "Rejected", StringComparison.OrdinalIgnoreCase))
                    {
                        linkedClaim.Status = "Rejected";
                        linkedClaim.RejectionReason = reason;
                        linkedClaim.RowVersion += 1;
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(reqRow.LinkedDecisionId))
            {
                var linkedDecision = await db.Set<OwnerDecisionItem>()
                    .FirstOrDefaultAsync(d => d.Id == reqRow.LinkedDecisionId && d.ProjectId == projectId, ct);
                if (linkedDecision is not null)
                {
                    if (linkedDecision.Status is "Approved" or "Selected" or "Confirmed")
                    {
                        return Results.Conflict(new { error = "Cannot reject a requisition after the Project Owner has approved a brand selection." });
                    }
                    if (!string.Equals(linkedDecision.Status, "Rejected", StringComparison.OrdinalIgnoreCase))
                    {
                        linkedDecision.Status = "Rejected";
                        linkedDecision.OwnerChoiceNote = reason;
                        linkedDecision.DecisionMadeAt = DateTimeOffset.UtcNow;
                        linkedDecision.RowVersion += 1;
                    }
                }
            }

            reqRow.Status = "Rejected";
            reqRow.PmDecisionNotes = reason;
            reqRow.ReviewedByPmUserId = actor.UserId;
        }
        else if (string.Equals(input.Decision, "Approve", StringComparison.OrdinalIgnoreCase)
                 || string.Equals(input.Decision, "ApproveForQuote", StringComparison.OrdinalIgnoreCase))
        {
            reqRow.Status = "ApprovedForQuote";
            if (!string.IsNullOrWhiteSpace(input.Notes)) reqRow.PmDecisionNotes = input.Notes.Trim();
            reqRow.ReviewedByPmUserId = actor.UserId;
        }
        else
        {
            return Results.BadRequest(new { error = "Unsupported decision. Use ApproveForQuote or Reject." });
        }

        await db.SaveChangesAsync(ct);
        var users = await db.Users.AsNoTracking().Where(u => u.Id == reqRow.RequestedByUserId).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var tasks = await db.Set<ProjectTask>().AsNoTracking().Where(t => t.Id == reqRow.TaskId).ToDictionaryAsync(t => t.Id, ct);
        var milestones = await db.Set<Milestone>().AsNoTracking().Where(m => m.ProjectId == projectId).ToDictionaryAsync(m => m.Id, m => m.Title, ct);
        return Results.Ok(ContractorOperationsEndpoints.MapMaterialRequestDto(reqRow, users, tasks, milestones));
    }

    private static async Task<IResult> CreateOwnerBrandDecision(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct);
        if (project is null) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var input = await http.Request.ReadFromJsonAsync<CreateOwnerBrandDecisionInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.Title) || input.Options is null || input.Options.Length < 2)
        {
            return Results.BadRequest(new { error = "Title and at least 2 brand/finish options are required to create an Owner Decision." });
        }
        if (input.Options.Any(o => string.IsNullOrWhiteSpace(o.OptionName) || string.IsNullOrWhiteSpace(o.Brand)))
        {
            return Results.BadRequest(new { error = "Each option must include both brand and option name." });
        }

        MaterialRequest? linkedReq = null;
        string? milestoneId = !string.IsNullOrWhiteSpace(input.MilestoneId)
            && await db.Set<Milestone>().AsNoTracking().AnyAsync(m => m.Id == input.MilestoneId && m.ProjectId == projectId, ct)
            ? input.MilestoneId
            : null;
        if (!string.IsNullOrWhiteSpace(input.MaterialRequestId))
        {
            linkedReq = await db.Set<MaterialRequest>().FirstOrDefaultAsync(r => r.Id == input.MaterialRequestId && r.ProjectId == projectId, ct);
            if (linkedReq is not null && milestoneId is null)
            {
                milestoneId = await db.Set<ProjectTask>().AsNoTracking()
                    .Where(t => t.Id == linkedReq.TaskId)
                    .Select(t => t.MilestoneId)
                    .FirstOrDefaultAsync(ct);
            }
        }

        var seq = await db.Set<OwnerDecisionItem>().CountAsync(d => d.ProjectId == projectId, ct) + 1;
        var shortProj = projectId.Length >= 4 ? projectId[^4..].ToUpperInvariant() : "PRJ";
        var code = $"DEC-{shortProj}-{seq:000}";
        while (await db.Set<OwnerDecisionItem>().AnyAsync(d => d.ProjectId == projectId && d.DecisionCode == code, ct))
        {
            seq++;
            code = $"DEC-{shortProj}-{seq:000}";
        }

        var now = DateTimeOffset.UtcNow;
        var dueDate = DateOnly.TryParse(input.DueDate, out var parsedDue)
            ? parsedDue
            : (linkedReq?.NeedByDate ?? DateOnly.FromDateTime(now.UtcDateTime.AddDays(5)));

        var decision = new OwnerDecisionItem
        {
            Id = "dec_" + Guid.NewGuid().ToString("N")[..14],
            ProjectId = projectId,
            MilestoneId = milestoneId,
            DecisionCode = code,
            Title = input.Title.Trim(),
            Description = string.IsNullOrWhiteSpace(input.Description)
                ? $"Select preferred brand & specification for {input.Title.Trim()}. Options with additional cost will be tracked transparently as a milestone variation."
                : input.Description.Trim(),
            Category = string.IsNullOrWhiteSpace(input.Category) ? "MaterialSpec" : input.Category.Trim(),
            DueDate = dueDate,
            Status = "Pending",
            CreatedAt = now,
            RowVersion = 1L
        };
        db.Set<OwnerDecisionItem>().Add(decision);

        var createdOpts = input.Options.Select(o => new DecisionOption
        {
            Id = "opt_" + Guid.NewGuid().ToString("N")[..14],
            DecisionItemId = decision.Id,
            OptionName = o.OptionName.Trim(),
            Brand = o.Brand.Trim(),
            SupplierName = string.IsNullOrWhiteSpace(o.SupplierName) ? null : o.SupplierName.Trim(),
            UnitCostImpactMinorUnits = o.UnitCostImpactLkr * 100L,
            ImageUrl = string.IsNullOrWhiteSpace(o.ImageUrl) ? string.Empty : o.ImageUrl.Trim(),
            Description = string.IsNullOrWhiteSpace(o.Description) ? null : o.Description.Trim(),
            IsRecommended = o.IsRecommended,
            CreatedAt = now
        }).ToList();
        db.Set<DecisionOption>().AddRange(createdOpts);

        if (linkedReq is not null)
        {
            linkedReq.RequiresOwnerSelection = true;
            linkedReq.SelectionCategory = decision.Category;
            linkedReq.LinkedDecisionId = decision.Id;
            linkedReq.SelectionStatus = "PublishedToOwner";
            linkedReq.ReviewedByPmUserId = actor.UserId;
        }

        if (!string.IsNullOrWhiteSpace(project.OwnerUserId))
        {
            db.Set<Notification>().Add(new Notification
            {
                Id = "ntf_" + Guid.NewGuid().ToString("N")[..14],
                RecipientUserId = project.OwnerUserId,
                ProjectId = projectId,
                Category = "Decisions",
                Title = $"Brand Selection Needed: {decision.Title}",
                Body = $"Contractor PM submitted {createdOpts.Count} brand/specification options for your selection.",
                SourceEntityId = decision.Id,
                DeepLinkRoute = $"/projects/{projectId}/decisions/{decision.Id}",
                CreatedAt = now
            });
        }

        await db.SaveChangesAsync(ct);

        var msTitle = milestoneId is not null
            ? await db.Set<Milestone>().AsNoTracking().Where(m => m.Id == milestoneId).Select(m => m.Title).FirstOrDefaultAsync(ct)
            : null;
        return Results.Created($"/v1/contractor/projects/{projectId}/decisions/{decision.Id}", new
        {
            id = decision.Id,
            projectId = decision.ProjectId,
            decisionCode = decision.DecisionCode,
            title = decision.Title,
            description = decision.Description,
            category = decision.Category,
            milestoneId = decision.MilestoneId,
            milestoneTitle = msTitle,
            dueDate = decision.DueDate.ToString("yyyy-MM-dd"),
            status = decision.Status,
            selectedOptionId = decision.SelectedOptionId,
            selectedOptionName = (string?)null,
            ownerChoiceNote = decision.OwnerChoiceNote,
            costImpactLkr = 0m,
            createdAt = decision.CreatedAt.ToString("O"),
            options = createdOpts.Select(o => new
            {
                id = o.Id,
                optionName = o.OptionName,
                brand = o.Brand,
                supplierName = o.SupplierName,
                unitCostImpactLkr = o.UnitCostImpactMinorUnits / 100m,
                imageUrl = o.ImageUrl,
                description = o.Description,
                isRecommended = o.IsRecommended,
                isSelected = false
            }).ToArray()
        });
    }

    private static async Task<IResult> CreateMaterialAdvanceClaim(string projectId, string requestId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var reqRow = await db.Set<MaterialRequest>().FirstOrDefaultAsync(r => r.Id == requestId && r.ProjectId == projectId, ct);
        if (reqRow is null) return Results.NotFound();
        if (!string.IsNullOrWhiteSpace(reqRow.LinkedClaimId))
            return Results.Conflict(new { error = "A Material Advance claim is already linked to this requisition." });
        if (reqRow.RequiresOwnerSelection)
        {
            var selectionDone = string.Equals(reqRow.SelectionStatus, "OwnerSelected", StringComparison.OrdinalIgnoreCase)
                || string.Equals(reqRow.SelectionStatus, "OwnerConfirmed", StringComparison.OrdinalIgnoreCase);
            if (!selectionDone && !string.IsNullOrWhiteSpace(reqRow.LinkedDecisionId))
            {
                var decStatus = await db.Set<OwnerDecisionItem>().AsNoTracking()
                    .Where(d => d.Id == reqRow.LinkedDecisionId)
                    .Select(d => d.Status)
                    .FirstOrDefaultAsync(ct);
                selectionDone = string.Equals(decStatus, "Selected", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(decStatus, "Approved", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(decStatus, "Confirmed", StringComparison.OrdinalIgnoreCase);
            }
            if (!selectionDone)
            {
                return Results.Conflict(new { error = "Owner brand/finish response is required before requesting full payment." });
            }
        }

        var input = await http.Request.ReadFromJsonAsync<CreateMaterialAdvanceInput>(ct);
        if (input is null || input.AmountLkr <= 0)
            return Results.BadRequest(new { error = "Positive Material Advance amountLkr is required." });

        var task = await db.Set<ProjectTask>().AsNoTracking().FirstOrDefaultAsync(t => t.Id == reqRow.TaskId, ct);
        var milestoneId = task?.MilestoneId;
        var milestoneTitle = milestoneId is not null
            ? await db.Set<Milestone>().AsNoTracking().Where(m => m.Id == milestoneId).Select(m => m.Title).FirstOrDefaultAsync(ct) ?? "Project Work Stage"
            : "Project Work Stage";

        var agreed = await db.Set<Agreement>().AsNoTracking()
            .Where(a => a.ProjectId == projectId && a.Status != "Cancelled" && a.Status != "Superseded")
            .OrderByDescending(a => a.AgreementVersion)
            .FirstOrDefaultAsync(ct);
        var retentionPct = agreed?.RetentionPct ?? RetentionPolicyCalculator.DefaultRetentionPct;

        var seq = await db.Set<MilestoneClaim>().CountAsync(c => c.ProjectId == projectId, ct) + 1;
        var claimSuffix = (projectId.Length >= 4 ? projectId[^4..] : projectId).ToUpperInvariant();
        string claimNumber;
        do
        {
            claimNumber = $"CLM-{claimSuffix}-{seq:000}";
            seq++;
        }
        while (await db.Set<MilestoneClaim>().AnyAsync(c => c.ProjectId == projectId && c.ClaimNumber == claimNumber, ct));

        var now = DateTimeOffset.UtcNow;
        var grossMinor = input.AmountLkr * 100L;
        var breakdown = RetentionPolicyCalculator.ComputeClaimBreakdown("MaterialAdvance", grossMinor, retentionPct);
        var claim = new MilestoneClaim
        {
            Id = "clm_" + Guid.NewGuid().ToString("N")[..14],
            ProjectId = projectId,
            MilestoneId = milestoneId,
            ClaimNumber = claimNumber,
            ClaimType = "MaterialAdvance",
            SourceReferenceId = reqRow.Id,
            BaseAmountMinorUnits = grossMinor,
            VariationAmountMinorUnits = 0L,
            UnforeseenAmountMinorUnits = 0L,
            TotalClaimedMinorUnits = grossMinor,
            Status = "Submitted",
            SubmittedAt = now,
            CreatedAt = now
        };
        db.Set<MilestoneClaim>().Add(claim);

        reqRow.LinkedClaimId = claim.Id;
        reqRow.Status = reqRow.Status == "PendingPM" ? "ApprovedForQuote" : reqRow.Status;
        if (!string.IsNullOrWhiteSpace(input.Notes)) reqRow.PmDecisionNotes = input.Notes.Trim();
        reqRow.ReviewedByPmUserId = actor.UserId;

        await db.SaveChangesAsync(ct);
        return Results.Created($"/v1/contractor/projects/{projectId}/claims/{claim.Id}", new
        {
            id = claim.Id,
            projectId = claim.ProjectId,
            milestoneId = claim.MilestoneId ?? "ms-general",
            milestoneTitle,
            claimNumber = claim.ClaimNumber,
            claimCategory = claim.ClaimType,
            sourceReferenceId = claim.SourceReferenceId,
            title = string.IsNullOrWhiteSpace(input.Title) ? $"Material Full Payment: {reqRow.MaterialName}" : input.Title.Trim(),
            supportingEvidenceTitle = $"{claim.ClaimNumber} Requisition {reqRow.MaterialName} ({reqRow.RequestedQty} {reqRow.Unit})",
            evidenceFiles = Array.Empty<string>(),
            claimAmountLkr = grossMinor / 100m,
            plannedBaseCostLkr = grossMinor / 100m,
            variationExtraCostLkr = 0m,
            unforeseenExtraCostLkr = 0m,
            baseAmountLkr = grossMinor / 100m,
            variationAmountLkr = 0m,
            totalAmountLkr = grossMinor / 100m,
            retentionPct = breakdown.RetentionPct,
            retentionHoldbackLkr = breakdown.RetentionHoldbackMinorUnits / 100m,
            netPayableLkr = breakdown.NetPayableMinorUnits / 100m,
            status = claim.Status,
            submittedAt = claim.SubmittedAt?.ToString("O"),
            verifiedAmountLkr = 0m,
            outstandingBalanceLkr = breakdown.NetPayableMinorUnits / 100m,
            remittances = Array.Empty<object>()
        });
    }

    private static async Task<IResult> DisbursePurchaseOrder(string projectId, string poId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null || string.IsNullOrWhiteSpace(orgId)) return error ?? Results.Forbid();
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var po = await db.Set<ExternalPurchaseOrder>().FirstOrDefaultAsync(p => p.Id == poId && p.ProjectId == projectId, ct);
        if (po is null) return Results.NotFound();
        if (string.Equals(po.PaymentStatus, "PaidDisbursed", StringComparison.OrdinalIgnoreCase))
            return Results.Conflict(new { error = "This Purchase Order has already been disbursed to vendor and posted to stage expenses." });

        var hasReceipts = await db.Set<MaterialReceipt>().AsNoTracking().AnyAsync(r => r.PoId == po.Id && r.ProjectId == projectId, ct);
        if (!hasReceipts)
            return Results.Conflict(new { error = "Site Supervisor must verify and attest at least one Gate Delivery Receipt before vendor disbursement." });

        var hasUnresolvedDispute = await db.Set<MaterialReceipt>().AsNoTracking().AnyAsync(r =>
            r.PoId == po.Id
            && r.ProjectId == projectId
            && r.ConditionStatus == "Discrepancy"
            && r.ReviewStatus != "Resolved", ct);
        if (hasUnresolvedDispute)
            return Results.Conflict(new { error = "Resolve active gate delivery discrepancies before disbursing vendor payment." });

        var input = await http.Request.ReadFromJsonAsync<DisbursePoInput>(ct);
        var vendor = await db.Set<ExternalVendor>().AsNoTracking().FirstOrDefaultAsync(v => v.Id == po.VendorId, ct);
        var milestoneId = po.MilestoneId;
        if (milestoneId is null && !string.IsNullOrWhiteSpace(po.MaterialRequestId))
        {
            var reqTaskId = await db.Set<MaterialRequest>().AsNoTracking().Where(r => r.Id == po.MaterialRequestId).Select(r => r.TaskId).FirstOrDefaultAsync(ct);
            if (!string.IsNullOrWhiteSpace(reqTaskId))
                milestoneId = await db.Set<ProjectTask>().AsNoTracking().Where(t => t.Id == reqTaskId).Select(t => t.MilestoneId).FirstOrDefaultAsync(ct);
        }

        var now = DateTimeOffset.UtcNow;
        var payDate = DateOnly.TryParse(input?.PaymentDate, out var pd) ? pd : DateOnly.FromDateTime(now.UtcDateTime);
        var exp = new ContractorExpense
        {
            Id = "exp_" + Guid.NewGuid().ToString("N")[..14],
            ProjectId = projectId,
            MilestoneId = milestoneId,
            OrgId = orgId,
            ExpenseDate = payDate,
            Category = "Materials",
            Description = $"PO {po.PoNumber} Vendor Settlement" + (string.IsNullOrWhiteSpace(input?.Notes) ? "" : $" · {input!.Notes!.Trim()}"),
            AmountMinorUnits = po.TotalAmountMinorUnits,
            PaymentMode = string.IsNullOrWhiteSpace(input?.PaymentMode) ? "BankTransfer" : input!.PaymentMode!.Trim(),
            PaidTo = vendor?.VendorName ?? "Approved Vendor",
            ReceiptUrl = !string.IsNullOrWhiteSpace(input?.ReceiptUrl)
                ? input!.ReceiptUrl!.Trim()
                : (string.IsNullOrWhiteSpace(input?.PaymentRef) ? po.PoNumber : input!.PaymentRef!.Trim()),
            LoggedByUserId = actor.UserId,
            CreatedAt = now
        };
        db.Set<ContractorExpense>().Add(exp);

        po.MilestoneId ??= milestoneId;
        po.PaymentStatus = "PaidDisbursed";
        po.ExpenseId = exp.Id;
        po.PaidAt = now;
        if (string.Equals(po.Status, "Delivered", StringComparison.OrdinalIgnoreCase))
            po.Status = "Closed";
        po.RowVersion += 1;

        await db.SaveChangesAsync(ct);
        return Results.Ok(new
        {
            poId = po.Id,
            status = po.Status,
            paymentStatus = po.PaymentStatus,
            expense = ContractorOperationsEndpoints.MapExpenseDto(exp, exp.MilestoneId)
        });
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
            var (allMilestonesAccepted, _, _) = await ContractorOperationsEndpoints.GetMilestoneCompletionGateAsync(db, projectId, ct);
            if (!allMilestonesAccepted)
            {
                return Results.Conflict(new { errorCode = "HND_MILESTONES_INCOMPLETE", error = "All project milestones and tasks must reach 100% Owner acceptance before publishing Digital Handover." });
            }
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

        if (!string.IsNullOrWhiteSpace(input.Notes) && input.Notes.TrimStart().StartsWith("{", StringComparison.Ordinal))
        {
            try
            {
                using var snap = JsonDocument.Parse(input.Notes);
                if (snap.RootElement.TryGetProperty("warranties", out var wArr) && wArr.ValueKind == JsonValueKind.Array && wArr.GetArrayLength() > 0)
                {
                    var firstWar = wArr[0];
                    if (firstWar.TryGetProperty("documentUrl", out var wUrl) && !string.IsNullOrWhiteSpace(wUrl.GetString()))
                        handover.WarrantyDocsPackUrl = wUrl.GetString();
                }
                if (snap.RootElement.TryGetProperty("documents", out var dArr) && dArr.ValueKind == JsonValueKind.Array && dArr.GetArrayLength() > 0)
                {
                    var firstDoc = dArr[0];
                    if (firstDoc.TryGetProperty("documentUrl", out var dUrl) && !string.IsNullOrWhiteSpace(dUrl.GetString()))
                        handover.CompletionCertificateUrl = dUrl.GetString();
                }
            }
            catch (JsonException) { }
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
