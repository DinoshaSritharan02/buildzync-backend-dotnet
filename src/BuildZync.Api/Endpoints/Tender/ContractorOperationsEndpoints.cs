using System.Security.Cryptography;
using System.Text;
using BuildZync.Application.Identity;
using BuildZync.Api.Endpoints.Tender;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Procurement;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Workforce;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Api.Endpoints.Tender;

public sealed record StaffInviteCreateInput(string FullName, string Email, string Role, string[] AssignedProjectIds, string? Phone = null);
public sealed record RevokeStaffInput(string Reason);
public sealed record CreateExpenseInput(string Category, string Description, long AmountLkr, string PaymentMode, string PaidTo, string ExpenseDate);
public sealed record CreateClaimInput(string Title, string ClaimType, string? MilestoneId, long BaseAmountLkr, long VariationAmountLkr);
public sealed record VerifyPaymentInput(long AmountAcknowledgedLkr, string? Notes = null);
public sealed record CreateVariationInput(string Title, string Description, long CostImpactLkr, int TimeImpactDays);
public sealed record ContractorChatSendInput(string BodyText, string? ThreadId = null);
public sealed record RegisterSiteWorkerInput(string FullName, string Trade, string? Phone = null);
public sealed record MarkWorkerAttendanceInput(string WorkerId, string Date, string Status, string? AuditNote = null);
public sealed record SubmitDailySiteReportInput(string ReportDate, string WeatherCondition, string SummaryOfWork, int LabourHeadcount, string? MachineryOnSite = null);

/// <summary>
/// PostgreSQL-backed Contractor PM & Site Supervisor endpoints covering dashboard aggregates,
/// projects portfolio, client relationship directory, staff management, active finance, variations,
/// documents, procurement, handover, chat, and daily site operations.
/// </summary>
public static class ContractorOperationsEndpoints
{
    public static IEndpointRouteBuilder MapContractorOperationsEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/v1/contractor/dashboard", GetDashboard);
        app.MapGet("/v1/contractor/projects", ListProjects);
        app.MapGet("/v1/contractor/projects/{projectId}", GetProjectWorkspace);

        app.MapGet("/v1/contractor/clients/kpis", GetClientKpis);
        app.MapGet("/v1/contractor/clients/{clientKey}/finance", GetClientFinance);
        app.MapGet("/v1/contractor/clients/{clientKey}", GetClientDetail);
        app.MapGet("/v1/contractor/clients", ListClients);

        app.MapGet("/v1/contractor/staff", ListStaffDirectory);
        app.MapPost("/v1/contractor/staff/invitations", InviteStaffMember);
        app.MapPost("/v1/contractor/staff/invitations/{invitationId}/resend", ResendStaffInvitation);
        app.MapPost("/v1/contractor/staff/assignments/{assignmentId}/revoke", RevokeStaffAssignment);

        app.MapGet("/v1/contractor/projects/{projectId}/finance", GetProjectFinance);
        app.MapPost("/v1/contractor/projects/{projectId}/claims", SubmitMilestoneClaim);
        app.MapPost("/v1/contractor/projects/{projectId}/expenses", LogContractorExpense);
        app.MapPost("/v1/contractor/payments/{paymentId}/verify", VerifyExternalPayment);

        app.MapGet("/v1/contractor/projects/{projectId}/variations", ListProjectVariations);
        app.MapPost("/v1/contractor/projects/{projectId}/variations", CreateProjectVariation);
        app.MapGet("/v1/contractor/projects/{projectId}/documents", ListProjectDocuments);
        app.MapGet("/v1/contractor/projects/{projectId}/procurement", GetProjectProcurement);
        app.MapGet("/v1/contractor/projects/{projectId}/handover", GetProjectHandover);
        app.MapGet("/v1/contractor/projects/{projectId}/chat", ListProjectChat);
        app.MapPost("/v1/contractor/projects/{projectId}/chat/messages", SendProjectChatMessage);

        app.MapGet("/v1/supervisor/projects/{projectId}/operations", GetSupervisorOperations);
        app.MapPost("/v1/supervisor/projects/{projectId}/workers", RegisterSiteWorker);
        app.MapPost("/v1/supervisor/projects/{projectId}/attendance", MarkAttendance);
        app.MapPost("/v1/supervisor/projects/{projectId}/daily-reports", SubmitDailySiteReport);
        app.MapGet("/v1/contractor/reports/audit-logs", ListOrgAuditEvents);

        return app;
    }

    private static async Task<(ActorContext? Actor, string? OrgId, IResult? Error)> ResolveContractorAsync(
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken ct,
        bool pmOnly = false)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, ct);
        if (!resolved.Authenticated || resolved.Actor is null)
        {
            return (null, null, Results.Unauthorized());
        }
        if (resolved.Actor.Role != ActorRole.ContractorPm && resolved.Actor.Role != ActorRole.SiteSupervisor)
        {
            return (null, null, Results.Forbid());
        }
        if (pmOnly && resolved.Actor.Role != ActorRole.ContractorPm)
        {
            return (null, null, Results.Forbid());
        }

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == resolved.Actor.UserId, ct);
        var orgId = user?.OrganisationId;
        if (string.IsNullOrWhiteSpace(orgId))
        {
            orgId = await db.Organisations.AsNoTracking()
                .Where(o => o.OwnerPmUserId == resolved.Actor.UserId)
                .Select(o => o.Id)
                .FirstOrDefaultAsync(ct);
        }

        return (resolved.Actor, orgId, null);
    }

    private static async Task<IResult> GetDashboard(HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ResolveContractorAsync(http, db, ct);
        if (error is not null || actor is null) return error!;
        if (string.IsNullOrWhiteSpace(orgId))
        {
            return Results.Ok(new { projects = Array.Empty<object>(), ownerLinkedCount = 0, awaitingCount = 0, openTendersCount = 0, pendingAgreementsCount = 0, activeStaffCount = 0, openIssuesCount = 0, actionQueueCount = 0 });
        }

        var projects = await db.Projects.AsNoTracking()
            .Where(p => p.AwardedContractorOrgId == orgId && (p.Status == "ACTIVE" || p.Status == "HANDOVER" || p.Status == "COMPLETED"))
            .OrderByDescending(p => p.UpdatedAt)
            .ToListAsync(ct);

        if (actor.Role == ActorRole.SiteSupervisor)
        {
            var assignedProjIds = (await db.Set<StaffAssignment>().AsNoTracking()
                .Where(sa => sa.UserId == actor.UserId && sa.IsActive)
                .Select(sa => sa.ProjectId)
                .ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
            projects = projects.Where(p => assignedProjIds.Contains(p.Id)).ToList();
        }

        var projIds = projects.Select(p => p.Id).ToArray();
        var tasks = await db.Set<ProjectTask>().AsNoTracking().Where(t => projIds.Contains(t.ProjectId)).ToListAsync(ct);

        var openTendersCount = await db.Set<TenderInvitation>().AsNoTracking()
            .CountAsync(i => i.OrgId == orgId && (i.Status == "Invited" || i.Status == "Accepted"), ct);
        var pendingAgreementsCount = await db.Set<Agreement>().AsNoTracking()
            .CountAsync(a => a.OrgId == orgId && a.Status != "Activated", ct);
        var activeStaffCount = await db.Set<StaffAssignment>().AsNoTracking()
            .CountAsync(sa => sa.OrgId == orgId && sa.IsActive, ct);
        var openIssuesCount = tasks.Count(t => t.OwnerIssueStatus == "Flagged");

        var projectDtos = projects.Select(p =>
        {
            var pTasks = tasks.Where(t => t.ProjectId == p.Id).ToList();
            var reported = pTasks.Count > 0 ? (int)Math.Round(pTasks.Average(t => t.CompletionPct)) : (p.Status == "COMPLETED" ? 100 : 25);
            var accepted = pTasks.Count > 0 ? (int)Math.Round(pTasks.Where(t => t.OwnerAccepted).Sum(t => 100.0) / pTasks.Count) : (p.Status == "COMPLETED" ? 100 : 15);
            return new
            {
                id = p.Id,
                title = p.Title,
                district = p.District,
                originType = p.OriginType == "ContractorOriginated" ? "ContractorOriginated" : "OwnerProject",
                status = p.Status == "COMPLETED" ? "Completed" : "Active",
                reportedProgress = reported,
                acceptedProgress = accepted,
                contractAmount = $"LKR {p.ApprovedContractMinorUnits / 100_000_000.0:0.00}M",
                targetDate = (p.ExpectedCompletionDate ?? DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(6))).ToString("dd MMM yyyy"),
                coverImage = "/assets/images/Project 4tos/2058710d-574f-48eb-b61c-d06277e5a9fe.webp"
            };
        }).ToArray();

        return Results.Ok(new
        {
            projects = projectDtos,
            ownerLinkedCount = projects.Count(p => p.OwnerUserId is not null),
            awaitingCount = pendingAgreementsCount,
            openTendersCount,
            pendingAgreementsCount,
            activeStaffCount,
            openIssuesCount,
            actionQueueCount = openTendersCount + pendingAgreementsCount + openIssuesCount
        });
    }

    private static async Task<IResult> ListProjects(HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ResolveContractorAsync(http, db, ct);
        if (error is not null || actor is null) return error!;
        if (string.IsNullOrWhiteSpace(orgId)) return Results.Ok(new { items = Array.Empty<object>() });

        var projects = await db.Projects.AsNoTracking()
            .Where(p => p.AwardedContractorOrgId == orgId)
            .OrderByDescending(p => p.UpdatedAt)
            .ToListAsync(ct);

        if (actor.Role == ActorRole.SiteSupervisor)
        {
            var assigned = (await db.Set<StaffAssignment>().AsNoTracking()
                .Where(sa => sa.UserId == actor.UserId && sa.IsActive)
                .Select(sa => sa.ProjectId)
                .ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
            projects = projects.Where(p => assigned.Contains(p.Id)).ToList();
        }

        var ownerIds = projects.Where(p => p.OwnerUserId is not null).Select(p => p.OwnerUserId!).Distinct().ToArray();
        var owners = await db.Users.AsNoTracking().Where(u => ownerIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
        var projIds = projects.Select(p => p.Id).ToArray();
        var tasks = await db.Set<ProjectTask>().AsNoTracking().Where(t => projIds.Contains(t.ProjectId)).ToListAsync(ct);

        var items = projects.Select(p =>
        {
            User? owner = p.OwnerUserId is not null && owners.TryGetValue(p.OwnerUserId, out var o) ? o : null;
            var pTasks = tasks.Where(t => t.ProjectId == p.Id).ToList();
            var progress = pTasks.Count > 0 ? (int)Math.Round(pTasks.Average(t => t.CompletionPct)) : (p.Status == "COMPLETED" ? 100 : 10);
            return new
            {
                id = p.Id,
                name = p.Title,
                clientName = owner?.FullName ?? "Private Owner",
                clientContactEmail = owner?.Email ?? string.Empty,
                district = p.District,
                location = p.Location,
                status = p.Status == "AGREEMENT_PENDING" ? "AGREEMENT" : p.Status,
                contractValueMinorUnits = p.ApprovedContractMinorUnits.ToString(),
                currency = "LKR",
                startDate = (p.StartDate ?? DateOnly.FromDateTime(p.CreatedAt.UtcDateTime)).ToString("yyyy-MM-dd"),
                targetCompletionDate = (p.ExpectedCompletionDate ?? DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(8))).ToString("yyyy-MM-dd"),
                progressPercentage = progress,
                organisationId = orgId,
                coverImageUrl = "/assets/images/Project 4tos/2058710d-574f-48eb-b61c-d06277e5a9fe.webp"
            };
        }).ToArray();

        return Results.Ok(new { items });
    }

    private static async Task<IResult> GetProjectWorkspace(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ResolveContractorAsync(http, db, ct);
        if (error is not null || actor is null) return error!;

        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct);
        if (project is null) return Results.NotFound();

        var owner = project.OwnerUserId is not null ? await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == project.OwnerUserId, ct) : null;
        var milestones = await db.Set<Milestone>().AsNoTracking().Where(m => m.ProjectId == projectId).OrderBy(m => m.SequenceOrder).ToListAsync(ct);
        var tasks = await db.Set<ProjectTask>().AsNoTracking().Where(t => t.ProjectId == projectId).OrderBy(t => t.TaskCode).ToListAsync(ct);
        var supervisorIds = tasks.Where(t => t.AssignedToUserId is not null).Select(t => t.AssignedToUserId!).Distinct().ToArray();
        var users = await db.Users.AsNoTracking().Where(u => supervisorIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        return Results.Ok(new
        {
            project = new
            {
                id = project.Id,
                name = project.Title,
                clientName = owner?.FullName ?? "Owner",
                clientContactEmail = owner?.Email ?? string.Empty,
                district = project.District,
                location = project.Location,
                status = project.Status,
                contractValueMinorUnits = project.ApprovedContractMinorUnits.ToString(),
                currency = "LKR",
                startDate = (project.StartDate ?? DateOnly.FromDateTime(project.CreatedAt.UtcDateTime)).ToString("yyyy-MM-dd"),
                targetCompletionDate = (project.ExpectedCompletionDate ?? DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(6))).ToString("yyyy-MM-dd"),
                progressPercentage = tasks.Count > 0 ? (int)Math.Round(tasks.Average(t => t.CompletionPct)) : 0,
                organisationId = orgId ?? string.Empty,
                coverImageUrl = "/assets/images/Project 4tos/2058710d-574f-48eb-b61c-d06277e5a9fe.webp"
            },
            milestones = milestones.Select(m => new
            {
                id = m.Id,
                projectId = m.ProjectId,
                title = m.Title,
                orderIndex = m.SequenceOrder,
                targetCompletionDate = m.TargetDate.ToString("yyyy-MM-dd"),
                status = m.Status == "Accepted" ? "QualityAccepted" : m.Status,
                tasks = tasks.Where(t => t.MilestoneId == m.Id).Select(t => MapProjectTask(t, users)).ToArray()
            }).ToArray()
        });
    }

    private static async Task<IResult> ListClients(HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (_, orgId, error) = await ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null) return error!;
        if (string.IsNullOrWhiteSpace(orgId)) return Results.Ok(new { items = Array.Empty<object>() });

        var summaries = await BuildClientSummariesAsync(db, orgId, ct);
        return Results.Ok(new { items = summaries });
    }

    private static async Task<IResult> GetClientDetail(string clientKey, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (_, orgId, error) = await ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null) return error!;
        if (string.IsNullOrWhiteSpace(orgId)) return Results.NotFound();

        var summaries = await BuildClientSummariesAsync(db, orgId, ct);
        var match = summaries.FirstOrDefault(s => string.Equals(s.Key, clientKey, StringComparison.OrdinalIgnoreCase));
        return match is null ? Results.NotFound() : Results.Ok(match);
    }

    private static async Task<IResult> GetClientKpis(HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (_, orgId, error) = await ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null) return error!;
        if (string.IsNullOrWhiteSpace(orgId))
        {
            return Results.Ok(new { verifiedClientsCount = 0, activeSitesCount = 0, completedHandoverCount = 0 });
        }

        var summaries = await BuildClientSummariesAsync(db, orgId, ct);
        return Results.Ok(new
        {
            verifiedClientsCount = summaries.Count,
            activeSitesCount = summaries.Sum(c => c.ActiveCount),
            completedHandoverCount = summaries.Sum(c => c.CompletedCount)
        });
    }

    private static async Task<IResult> GetClientFinance(string clientKey, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (_, orgId, error) = await ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null) return error!;
        if (string.IsNullOrWhiteSpace(orgId)) return Results.NotFound();

        var summaries = await BuildClientSummariesAsync(db, orgId, ct);
        var match = summaries.FirstOrDefault(s => string.Equals(s.Key, clientKey, StringComparison.OrdinalIgnoreCase));
        if (match is null) return Results.NotFound();

        return Results.Ok(new
        {
            totalContractPortfolioLkr = match.TotalContractLkr,
            verifiedCashReceivedLkr = match.AcknowledgedPaidLkr,
            pendingClaimValueLkr = match.PendingPaymentLkr,
            pendingDecisionsCount = match.PendingDecisionsCount,
            activeProjectsCount = match.ActiveCount,
            totalProjectsCount = match.Projects.Length
        });
    }

    private static async Task<IResult> ListStaffDirectory(HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (_, orgId, error) = await ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null) return error!;
        if (string.IsNullOrWhiteSpace(orgId))
        {
            return Results.Ok(new { ok = true, supervisors = Array.Empty<object>(), assignments = Array.Empty<object>(), assignableProjects = Array.Empty<object>() });
        }

        var orgProjects = await db.Projects.AsNoTracking().Where(p => p.AwardedContractorOrgId == orgId).ToListAsync(ct);
        var projById = orgProjects.ToDictionary(p => p.Id);
        var staffUsers = await db.Users.AsNoTracking().Where(u => u.OrganisationId == orgId && u.AccountCategory != AccountCategories.ContractorPm).ToListAsync(ct);
        var assignments = await db.Set<StaffAssignment>().AsNoTracking().Where(a => a.OrgId == orgId).ToListAsync(ct);
        var invitations = await db.Set<StaffInvitation>().AsNoTracking().Where(i => i.OrgId == orgId).ToListAsync(ct);

        var supervisors = staffUsers.Select(u =>
        {
            var userAssigns = assignments.Where(a => a.UserId == u.Id && a.IsActive).ToList();
            return new
            {
                id = u.Id,
                fullName = u.FullName,
                email = u.Email,
                phoneNumber = (string?)u.Phone,
                role = u.AccountCategory == AccountCategories.SiteSupervisor ? "SiteSupervisor" : "SiteEngineer",
                status = u.AccountState,
                invitedAt = u.RegisteredAt.ToString("O"),
                expiresAt = u.RegisteredAt.AddDays(7).ToString("O"),
                lastLoginAt = u.LastLoginAt?.ToString("O"),
                assignedProjectIds = userAssigns.Select(a => a.ProjectId).ToArray(),
                assignedProjectNames = userAssigns.Select(a => projById.TryGetValue(a.ProjectId, out var pr) ? pr.Title : a.ProjectId).ToArray(),
                userId = (string?)u.Id
            };
        }).ToList();

        foreach (var inv in invitations.Where(i => i.Status == "Pending"))
        {
            supervisors.Add(new
            {
                id = inv.Id,
                fullName = inv.FullName,
                email = inv.Email,
                phoneNumber = (string?)inv.Phone,
                role = inv.Role,
                status = "InvitationPending",
                invitedAt = inv.CreatedAt.ToString("O"),
                expiresAt = inv.ExpiresAt.ToString("O"),
                lastLoginAt = (string?)null,
                assignedProjectIds = Array.Empty<string>(),
                assignedProjectNames = Array.Empty<string>(),
                userId = (string?)null
            });
        }

        var assignmentDtos = assignments.Select(a => new
        {
            id = a.Id,
            supervisorId = a.UserId,
            projectId = a.ProjectId,
            projectName = projById.TryGetValue(a.ProjectId, out var pr) ? pr.Title : a.ProjectId,
            assignedAt = a.AssignedAt.ToString("O"),
            assignedBy = a.AssignedByUserId,
            isActive = a.IsActive
        }).ToArray();

        return Results.Ok(new
        {
            ok = true,
            supervisors,
            assignments = assignmentDtos,
            assignableProjects = orgProjects.Select(p => new { id = p.Id, title = p.Title, code = p.ProjectCode, district = p.District, status = p.Status }).ToArray()
        });
    }

    private static async Task<IResult> InviteStaffMember(HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;
        if (string.IsNullOrWhiteSpace(orgId)) return Results.BadRequest(new { ok = false, error = "Organisation not linked." });

        var input = await http.Request.ReadFromJsonAsync<StaffInviteCreateInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.FullName) || string.IsNullOrWhiteSpace(input.Email))
        {
            return Results.BadRequest(new { ok = false, error = "FullName and Email are required." });
        }

        var email = input.Email.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Email.ToLower() == email, ct))
        {
            return Results.Conflict(new { ok = false, error = "A platform account with this email already exists." });
        }

        var now = DateTimeOffset.UtcNow;
        var invite = new StaffInvitation
        {
            Id = "sinv_" + Guid.NewGuid().ToString("N")[..14],
            OrgId = orgId,
            InvitedByUserId = actor.UserId,
            Email = email,
            Phone = input.Phone?.Trim() ?? "+94 77 000 0000",
            Role = input.Role,
            FullName = input.FullName.Trim(),
            Status = "Pending",
            ExpiresAt = now.AddDays(7),
            CreatedAt = now,
            InviteTokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Guid.NewGuid().ToString("N")))).ToLowerInvariant()
        };
        db.Set<StaffInvitation>().Add(invite);
        await db.SaveChangesAsync(ct);

        return Results.Ok(new
        {
            ok = true,
            supervisor = new
            {
                id = invite.Id,
                fullName = invite.FullName,
                email = invite.Email,
                phoneNumber = invite.Phone,
                role = invite.Role,
                status = "InvitationPending",
                invitedAt = invite.CreatedAt.ToString("O"),
                expiresAt = invite.ExpiresAt.ToString("O"),
                assignedProjectIds = input.AssignedProjectIds ?? [],
                assignedProjectNames = Array.Empty<string>()
            },
            assignments = Array.Empty<object>()
        });
    }

    private static async Task<IResult> ResendStaffInvitation(string invitationId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (_, orgId, error) = await ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null) return error!;

        var inv = await db.Set<StaffInvitation>().FirstOrDefaultAsync(i => i.Id == invitationId && i.OrgId == orgId, ct);
        if (inv is null) return Results.NotFound();

        inv.ExpiresAt = DateTimeOffset.UtcNow.AddDays(7);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> RevokeStaffAssignment(string assignmentId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;

        var body = await http.Request.ReadFromJsonAsync<RevokeStaffInput>(ct);
        if (body is null || body.Reason.Trim().Length < 5)
        {
            return Results.BadRequest(new { ok = false, error = "Revocation reason must be at least 5 characters." });
        }

        var row = await db.Set<StaffAssignment>().FirstOrDefaultAsync(a => a.Id == assignmentId && a.OrgId == orgId, ct);
        if (row is null) return Results.NotFound();

        row.IsActive = false;
        row.RevokedAt = DateTimeOffset.UtcNow;
        db.Set<AuditLogEvent>().Add(new AuditLogEvent
        {
            Id = "aud_" + Guid.NewGuid().ToString("N")[..16],
            EntityType = "StaffAssignment",
            EntityId = row.Id,
            ActionType = "RevokeStaffAccess",
            ActorUserId = actor.UserId,
            ActorRole = "ContractorPm",
            ActorOrgId = orgId,
            ProjectId = row.ProjectId,
            Summary = $"Revoked project assignment for {row.UserId}.",
            Rationale = body.Reason.Trim(),
            OccurredAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> GetProjectFinance(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (_, orgId, error) = await ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();

        var claims = await db.Set<MilestoneClaim>().AsNoTracking().Where(c => c.ProjectId == projectId).OrderByDescending(c => c.CreatedAt).ToListAsync(ct);
        var payments = await db.Set<ExternalPaymentRecord>().AsNoTracking().Where(p => p.ProjectId == projectId).OrderByDescending(p => p.CreatedAt).ToListAsync(ct);
        var expenses = await db.Set<ContractorExpense>().AsNoTracking().Where(e => e.ProjectId == projectId).OrderByDescending(e => e.CreatedAt).ToListAsync(ct);

        return Results.Ok(new
        {
            claims = claims.Select(c => new
            {
                id = c.Id,
                projectId = c.ProjectId,
                milestoneId = c.MilestoneId,
                claimNumber = c.ClaimNumber,
                claimCategory = c.ClaimType,
                title = $"Interim Valuation {c.ClaimNumber}",
                baseAmountLkr = c.BaseAmountMinorUnits / 100,
                variationAmountLkr = c.VariationAmountMinorUnits / 100,
                totalAmountLkr = c.TotalClaimedMinorUnits / 100,
                status = c.Status,
                submittedAt = c.SubmittedAt.ToString("O"),
                remittances = payments.Where(p => p.ClaimId == c.Id).Select(p => new
                {
                    id = p.Id,
                    claimId = p.ClaimId,
                    referenceNumber = p.PaymentRef,
                    paymentMethod = p.PaymentMethod,
                    bankName = p.BankName,
                    amountSentLkr = p.AmountPaidMinorUnits / 100,
                    amountAcknowledgedLkr = (p.ReceivedAmountMinorUnits ?? p.AmountPaidMinorUnits) / 100,
                    dateSent = p.PaymentDate.ToString("yyyy-MM-dd"),
                    contractorAcknowledged = p.PmVerificationStatus == "Verified",
                    verifiedAt = p.VerifiedAt?.ToString("O")
                }).ToArray()
            }).ToArray(),
            expenses = expenses.Select(e => new
            {
                id = e.Id,
                projectId = e.ProjectId,
                date = e.ExpenseDate.ToString("yyyy-MM-dd"),
                category = e.Category,
                description = e.Description,
                amountLkr = e.AmountMinorUnits / 100,
                paymentMode = e.PaymentMode,
                paidTo = e.PaidTo
            }).ToArray()
        });
    }

    private static async Task<IResult> SubmitMilestoneClaim(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (_, orgId, error) = await ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();

        var input = await http.Request.ReadFromJsonAsync<CreateClaimInput>(ct);
        if (input is null || input.BaseAmountLkr < 0) return Results.BadRequest();

        var count = await db.Set<MilestoneClaim>().CountAsync(c => c.ProjectId == projectId, ct);
        var now = DateTimeOffset.UtcNow;
        var row = new MilestoneClaim
        {
            Id = "clm_" + Guid.NewGuid().ToString("N")[..14],
            ProjectId = projectId,
            MilestoneId = input.MilestoneId,
            ClaimNumber = $"CLM-{projectId[^4..].ToUpperInvariant()}-{count + 1:000}",
            ClaimType = string.IsNullOrWhiteSpace(input.ClaimType) ? "MilestoneProgress" : input.ClaimType,
            BaseAmountMinorUnits = input.BaseAmountLkr * 100L,
            VariationAmountMinorUnits = input.VariationAmountLkr * 100L,
            TotalClaimedMinorUnits = (input.BaseAmountLkr + input.VariationAmountLkr) * 100L,
            Status = "Submitted",
            SubmittedAt = now,
            CreatedAt = now
        };
        db.Set<MilestoneClaim>().Add(row);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/v1/contractor/projects/{projectId}/claims/{row.Id}", row);
    }

    private static async Task<IResult> LogContractorExpense(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null || string.IsNullOrWhiteSpace(orgId)) return error ?? Results.Forbid();

        var input = await http.Request.ReadFromJsonAsync<CreateExpenseInput>(ct);
        if (input is null || input.AmountLkr <= 0) return Results.BadRequest();

        var row = new ContractorExpense
        {
            Id = "exp_" + Guid.NewGuid().ToString("N")[..14],
            ProjectId = projectId,
            OrgId = orgId,
            ExpenseDate = DateOnly.TryParse(input.ExpenseDate, out var ed) ? ed : DateOnly.FromDateTime(DateTime.UtcNow),
            Category = input.Category,
            Description = input.Description,
            AmountMinorUnits = input.AmountLkr * 100L,
            PaymentMode = input.PaymentMode,
            PaidTo = input.PaidTo,
            LoggedByUserId = actor.UserId,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Set<ContractorExpense>().Add(row);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/v1/contractor/projects/{projectId}/expenses/{row.Id}", row);
    }

    private static async Task<IResult> VerifyExternalPayment(string paymentId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;

        var pay = await db.Set<ExternalPaymentRecord>().FirstOrDefaultAsync(p => p.Id == paymentId, ct);
        if (pay is null) return Results.NotFound();
        if (!await db.Projects.AnyAsync(p => p.Id == pay.ProjectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();

        var input = await http.Request.ReadFromJsonAsync<VerifyPaymentInput>(ct);
        var now = DateTimeOffset.UtcNow;
        pay.PmVerificationStatus = "Verified";
        pay.VerifiedByPmUserId = actor.UserId;
        pay.VerifiedAt = now;
        pay.ReconciledAt = now;
        if (input is not null && input.AmountAcknowledgedLkr > 0)
        {
            pay.ReceivedAmountMinorUnits = input.AmountAcknowledgedLkr * 100L;
        }
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { id = pay.Id, status = pay.PmVerificationStatus });
    }

    private static async Task<IResult> ListProjectVariations(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (_, orgId, error) = await ResolveContractorAsync(http, db, ct);
        if (error is not null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();

        var items = await db.Set<VariationRequest>().AsNoTracking().Where(v => v.ProjectId == projectId).OrderByDescending(v => v.CreatedAt).ToListAsync(ct);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> CreateProjectVariation(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();

        var input = await http.Request.ReadFromJsonAsync<CreateVariationInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.Title)) return Results.BadRequest();

        var count = await db.Set<VariationRequest>().CountAsync(v => v.ProjectId == projectId, ct);
        var row = new VariationRequest
        {
            Id = "var_" + Guid.NewGuid().ToString("N")[..14],
            ProjectId = projectId,
            RequestCode = $"VAR-{count + 1:000}",
            Title = input.Title.Trim(),
            Description = input.Description.Trim(),
            CostImpactMinorUnits = input.CostImpactLkr * 100L,
            TimeImpactDays = input.TimeImpactDays,
            InitiatorRole = "ContractorPM",
            InitiatorUserId = actor.UserId,
            Status = "PendingOwner",
            OwnerApprovalStatus = "Pending",
            ContractorApprovalStatus = "Approved",
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Set<VariationRequest>().Add(row);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/v1/contractor/projects/{projectId}/variations/{row.Id}", row);
    }

    private static async Task<IResult> ListProjectDocuments(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (_, orgId, error) = await ResolveContractorAsync(http, db, ct);
        if (error is not null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();

        var docs = await db.Set<ProjectDocument>().AsNoTracking().Where(d => d.ProjectId == projectId).OrderByDescending(d => d.UpdatedAt).ToListAsync(ct);
        return Results.Ok(new { items = docs });
    }

    private static async Task<IResult> GetProjectProcurement(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (_, orgId, error) = await ResolveContractorAsync(http, db, ct);
        if (error is not null) return error!;
        if (string.IsNullOrWhiteSpace(orgId)) return Results.Forbid();

        var vendors = await db.Set<ExternalVendor>().AsNoTracking().Where(v => v.OrgId == orgId).ToListAsync(ct);
        var requests = await db.Set<MaterialRequest>().AsNoTracking().Where(r => r.ProjectId == projectId).ToListAsync(ct);
        var pos = await db.Set<ExternalPurchaseOrder>().AsNoTracking().Where(p => p.ProjectId == projectId).ToListAsync(ct);
        return Results.Ok(new { vendors, requests, purchaseOrders = pos });
    }

    private static async Task<IResult> GetProjectHandover(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (_, orgId, error) = await ResolveContractorAsync(http, db, ct);
        if (error is not null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();

        var handover = await db.Set<DigitalHandover>().AsNoTracking().FirstOrDefaultAsync(h => h.ProjectId == projectId, ct);
        return Results.Ok(new { handover });
    }

    private static async Task<IResult> ListProjectChat(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (_, orgId, error) = await ResolveContractorAsync(http, db, ct);
        if (error is not null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();

        var threads = await db.Set<ProjectChatThread>().AsNoTracking().Where(t => t.ProjectId == projectId).ToListAsync(ct);
        var messages = await db.Set<ProjectChatMessage>().AsNoTracking().Where(m => m.ProjectId == projectId).OrderBy(m => m.SentAt).ToListAsync(ct);
        return Results.Ok(new { threads, messages });
    }

    private static async Task<IResult> SendProjectChatMessage(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ResolveContractorAsync(http, db, ct);
        if (error is not null || actor is null) return error!;
        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.AwardedContractorOrgId == orgId, ct)) return Results.Forbid();

        var input = await http.Request.ReadFromJsonAsync<ContractorChatSendInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.BodyText)) return Results.BadRequest();

        var threadId = input.ThreadId;
        if (string.IsNullOrWhiteSpace(threadId))
        {
            threadId = await db.Set<ProjectChatThread>().Where(t => t.ProjectId == projectId).Select(t => t.Id).FirstOrDefaultAsync(ct);
            if (threadId is null)
            {
                var newThread = new ProjectChatThread { Id = "thr_" + Guid.NewGuid().ToString("N")[..12], ProjectId = projectId, ThreadKind = "ProjectGeneral", Visibility = "OwnerAndPm", CreatedByUserId = actor.UserId, CreatedAt = DateTimeOffset.UtcNow };
                db.Set<ProjectChatThread>().Add(newThread);
                threadId = newThread.Id;
            }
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
        return Results.Created($"/v1/contractor/projects/{projectId}/chat/{msg.Id}", msg);
    }

    private static async Task<IResult> GetSupervisorOperations(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (_, orgId, error) = await ResolveContractorAsync(http, db, ct);
        if (error is not null || string.IsNullOrWhiteSpace(orgId)) return error ?? Results.Forbid();

        var workers = await db.Set<WorkforceMember>().AsNoTracking().Where(w => w.OrgId == orgId).ToListAsync(ct);
        var attendance = await db.Set<AttendanceRecord>().AsNoTracking().Where(a => a.ProjectId == projectId).ToListAsync(ct);
        var muster = await db.Set<AttendanceMusterVerification>().AsNoTracking().Where(m => m.ProjectId == projectId).ToListAsync(ct);
        var dailyReports = await db.Set<DailySiteReport>().AsNoTracking().Where(d => d.ProjectId == projectId).OrderByDescending(d => d.ReportDate).ToListAsync(ct);
        var tasks = await db.Set<ProjectTask>().AsNoTracking().Where(t => t.ProjectId == projectId).OrderBy(t => t.TaskCode).ToListAsync(ct);

        return Results.Ok(new { workers, attendance, musterRecords = muster, dailyReports, tasks });
    }

    private static async Task<IResult> RegisterSiteWorker(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (_, orgId, error) = await ResolveContractorAsync(http, db, ct);
        if (error is not null || string.IsNullOrWhiteSpace(orgId)) return error ?? Results.Forbid();

        var input = await http.Request.ReadFromJsonAsync<RegisterSiteWorkerInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.FullName) || string.IsNullOrWhiteSpace(input.Trade)) return Results.BadRequest();

        var worker = new WorkforceMember
        {
            Id = "wf_" + Guid.NewGuid().ToString("N")[..14],
            OrgId = orgId,
            FullName = input.FullName.Trim(),
            TradeType = input.Trade.Trim(),
            SkillLevel = "Skilled",
            DailyWageMinorUnits = 400000L,
            Phone = input.Phone?.Trim(),
            Status = "Active",
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Set<WorkforceMember>().Add(worker);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/v1/supervisor/projects/{projectId}/workers/{worker.Id}", worker);
    }

    private static async Task<IResult> MarkAttendance(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, _, error) = await ResolveContractorAsync(http, db, ct);
        if (error is not null || actor is null) return error!;

        var input = await http.Request.ReadFromJsonAsync<MarkWorkerAttendanceInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.WorkerId)) return Results.BadRequest();

        var date = DateOnly.TryParse(input.Date, out var d) ? d : DateOnly.FromDateTime(DateTime.UtcNow);
        var rec = new AttendanceRecord
        {
            Id = "att_" + Guid.NewGuid().ToString("N")[..14],
            ProjectId = projectId,
            WorkforceMemberId = input.WorkerId,
            Date = date,
            IsPresent = input.Status != "Absent",
            HoursWorked = input.Status == "Present" ? 8.0m : input.Status == "HalfDay" ? 4.0m : 0.0m,
            SupervisorUserId = actor.UserId,
            CorrectionReason = input.AuditNote,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Set<AttendanceRecord>().Add(rec);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/v1/supervisor/projects/{projectId}/attendance/{rec.Id}", rec);
    }

    private static async Task<IResult> SubmitDailySiteReport(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, _, error) = await ResolveContractorAsync(http, db, ct);
        if (error is not null || actor is null) return error!;

        var input = await http.Request.ReadFromJsonAsync<SubmitDailySiteReportInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.SummaryOfWork)) return Results.BadRequest();

        var rec = new DailySiteReport
        {
            Id = "dsr_" + Guid.NewGuid().ToString("N")[..14],
            ProjectId = projectId,
            ReportDate = DateOnly.TryParse(input.ReportDate, out var d) ? d : DateOnly.FromDateTime(DateTime.UtcNow),
            WeatherCondition = input.WeatherCondition,
            SiteSupervisorUserId = actor.UserId,
            SummaryOfWork = input.SummaryOfWork.Trim(),
            LabourHeadcount = input.LabourHeadcount,
            MachineryOnSite = input.MachineryOnSite,
            Status = "Submitted",
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Set<DailySiteReport>().Add(rec);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/v1/supervisor/projects/{projectId}/daily-reports/{rec.Id}", rec);
    }

    private static async Task<IResult> ListOrgAuditEvents(HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (_, orgId, error) = await ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || string.IsNullOrWhiteSpace(orgId)) return error ?? Results.Forbid();

        var projectsCount = await db.Projects.AsNoTracking().CountAsync(p => p.AwardedContractorOrgId == orgId, ct);
        var agreementsCount = await db.Set<Agreement>().AsNoTracking().CountAsync(a => a.OrgId == orgId && a.ContractorSigned, ct);
        var auditRows = await db.Set<AuditLogEvent>().AsNoTracking()
            .Where(a => a.ActorOrgId == orgId)
            .OrderByDescending(a => a.OccurredAt)
            .Take(100)
            .ToListAsync(ct);

        return Results.Ok(new
        {
            stats = new
            {
                projectsTracked = projectsCount,
                signedAgreements = agreementsCount,
                auditEventsCount = auditRows.Count,
                notificationsCount = 0
            },
            items = auditRows.Select(a => new
            {
                id = a.Id,
                timestamp = a.OccurredAt.ToString("O"),
                eventType = a.ActionType,
                category = a.EntityType.Contains("Agreement") ? "Contract" : a.EntityType.Contains("Payment") ? "Finance" : "Security",
                actorName = a.ActorRole,
                actorRole = a.ActorRole,
                projectRef = a.ProjectId ?? "Organization Level",
                description = a.Summary,
                status = "Verified"
            }).ToArray()
        });
    }

    private static object MapProjectTask(ProjectTask t, Dictionary<string, string> users) => new
    {
        id = t.Id,
        projectId = t.ProjectId,
        milestoneId = t.MilestoneId,
        title = t.Title,
        description = t.Description ?? string.Empty,
        reportedPercentage = t.CompletionPct,
        publishedPercentage = t.PublishedToOwner ? t.CompletionPct : 0,
        acceptedPercentage = t.OwnerAccepted ? 100 : 0,
        status = t.OwnerAccepted ? "Accepted" : t.PublishedToOwner ? "Published" : t.Status,
        assignedSupervisorId = t.AssignedToUserId,
        assigneeName = t.AssignedToUserId is not null && users.TryGetValue(t.AssignedToUserId, out var n) ? n : "Assigned Staff",
        dueDate = t.PlannedEndDate.ToString("yyyy-MM-dd"),
        publishedToOwner = t.PublishedToOwner,
        ownerIssueNote = t.OwnerIssueNote,
        version = (int)t.RowVersion
    };

    private sealed record InternalClientSummary(
        string Key,
        string OwnerUserId,
        string FullName,
        string Initials,
        string Email,
        string Phone,
        string Classification,
        string AccountState,
        string PreferredLocale,
        string PrimaryDistrict,
        object[] Projects,
        int ActiveCount,
        int CompletedCount,
        long TotalContractLkr,
        long AcknowledgedPaidLkr,
        long PendingPaymentLkr,
        int PendingDecisionsCount);

    private static async Task<List<InternalClientSummary>> BuildClientSummariesAsync(
        BuildZyncDbContext db,
        string orgId,
        CancellationToken ct)
    {
        var projects = await db.Projects.AsNoTracking()
            .Where(p => p.AwardedContractorOrgId == orgId && p.OwnerUserId != null)
            .ToListAsync(ct);
        var ownerIds = projects.Select(p => p.OwnerUserId!).Distinct().ToArray();
        var owners = await db.Users.AsNoTracking().Where(u => ownerIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
        var projIds = projects.Select(p => p.Id).ToArray();
        var claims = await db.Set<MilestoneClaim>().AsNoTracking().Where(c => projIds.Contains(c.ProjectId)).ToListAsync(ct);
        var payments = await db.Set<ExternalPaymentRecord>().AsNoTracking().Where(p => projIds.Contains(p.ProjectId)).ToListAsync(ct);
        var decisions = await db.Set<OwnerDecisionItem>().AsNoTracking().Where(d => projIds.Contains(d.ProjectId) && d.Status == "Pending").ToListAsync(ct);
        var tasks = await db.Set<ProjectTask>().AsNoTracking().Where(t => projIds.Contains(t.ProjectId)).ToListAsync(ct);

        var result = new List<InternalClientSummary>();
        foreach (var group in projects.GroupBy(p => p.OwnerUserId!))
        {
            if (!owners.TryGetValue(group.Key, out var owner)) continue;
            var ownerProjects = group.ToList();
            var ownerProjIds = ownerProjects.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
            var paidMinor = payments.Where(p => ownerProjIds.Contains(p.ProjectId) && p.PmVerificationStatus == "Verified").Sum(p => p.ReceivedAmountMinorUnits ?? p.AmountPaidMinorUnits);
            var claimedMinor = claims.Where(c => ownerProjIds.Contains(c.ProjectId)).Sum(c => c.TotalClaimedMinorUnits);
            var parts = owner.FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var initials = string.Concat(parts.Take(2).Select(x => char.ToUpperInvariant(x[0])));

            result.Add(new InternalClientSummary(
                Key: owner.Id,
                OwnerUserId: owner.Id,
                FullName: owner.FullName,
                Initials: string.IsNullOrEmpty(initials) ? "OW" : initials,
                Email: owner.Email,
                Phone: owner.Phone,
                Classification: ownerProjects.Count > 1 ? "Repeat Property Investor" : "Residential Homeowner",
                AccountState: owner.AccountState,
                PreferredLocale: owner.PreferredLocale,
                PrimaryDistrict: ownerProjects[0].District,
                Projects: ownerProjects.Select(pr =>
                {
                    var pTasks = tasks.Where(t => t.ProjectId == pr.Id).ToList();
                    var rep = pTasks.Count > 0 ? (int)Math.Round(pTasks.Average(t => t.CompletionPct)) : 30;
                    var acc = pTasks.Count > 0 ? (int)Math.Round(pTasks.Count(t => t.OwnerAccepted) * 100.0 / pTasks.Count) : 20;
                    return (object)new
                    {
                        id = pr.Id,
                        title = pr.Title,
                        category = pr.ProjectType,
                        district = pr.District,
                        privateSiteAddress = pr.Location,
                        sizeDescription = $"{pr.RequestedHandoverMonths} Months",
                        status = pr.Status == "COMPLETED" ? "Completed" : "Active",
                        reportedProgressPercent = rep,
                        acceptedProgressPercent = acc,
                        originalContractLkr = (pr.BaselineBudgetMinorUnits ?? pr.ApprovedContractMinorUnits) / 100,
                        approvedContractLkr = pr.ApprovedContractMinorUnits / 100,
                        targetCompletionDate = (pr.ExpectedCompletionDate ?? DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(6))).ToString("yyyy-MM-dd"),
                        coverImageUrl = "/assets/images/Project 4tos/2058710d-574f-48eb-b61c-d06277e5a9fe.webp"
                    };
                }).ToArray(),
                ActiveCount: ownerProjects.Count(p => p.Status == "ACTIVE" || p.Status == "AGREEMENT_PENDING"),
                CompletedCount: ownerProjects.Count(p => p.Status == "COMPLETED" || p.Status == "HANDOVER"),
                TotalContractLkr: ownerProjects.Sum(p => p.ApprovedContractMinorUnits) / 100,
                AcknowledgedPaidLkr: paidMinor / 100,
                PendingPaymentLkr: Math.Max(0, claimedMinor - paidMinor) / 100,
                PendingDecisionsCount: decisions.Count(d => ownerProjIds.Contains(d.ProjectId))
            ));
        }
        return result;
    }
}
