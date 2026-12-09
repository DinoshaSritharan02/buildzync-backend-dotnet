using System.Text.Json;
using BuildZync.Api.Endpoints.Shared;
using BuildZync.Application.Identity;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Workforce;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Api.Endpoints.Tender;

public sealed record MarkAllAttendanceInput(
    string Date,
    string? AuditNote = null,
    string? MilestoneId = null,
    string? TaskId = null,
    decimal OvertimeHours = 0m);
public sealed record SubmitMusterPhotoInput(string Date, string PhotoUrl, string? FileName = null, string? Notes = null);
public sealed record VerifyMusterInput(string Date, bool Approve, string? PmNotes = null);
public sealed record DailyReportReviewActionInput(string? Notes = null, string? Reason = null);
public sealed record TaskBlockerInput(string Category, string Reason);
public sealed record TaskEvidenceDocumentInput(string Url, string FileName, string MimeType, string? FileAssetId = null);
public sealed record TaskCompletionSubmitInput(string[]? Photos = null, string? Notes = null, TaskEvidenceDocumentInput[]? Documents = null);

/// <summary>
/// PostgreSQL-backed Site Supervisor & PM field operations endpoints (workforce, attendance, muster, daily site reports, task lifecycle).
/// </summary>
public static class SupervisorOperationsEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapSupervisorOperationsEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var ops = app.MapGroup("/v1/supervisor/projects/{projectId}")
            .WithTags("Supervisor - Operations")
            .RequireCors("BuildZyncSessionBrowser");

        ops.MapGet("/operations", GetSupervisorOperations);
        ops.MapPost("/workers", RegisterSiteWorker);
        ops.MapPost("/attendance", MarkAttendance);
        ops.MapPost("/attendance/mark-all", MarkAllPresent);
        ops.MapPost("/attendance/muster-photo", SubmitMusterPhoto);
        ops.MapPost("/attendance/muster-photo/verify", VerifyOrFlagMuster);
        ops.MapPost("/daily-reports/submit-log", SubmitDailySiteReport);
        ops.MapPost("/daily-reports/{reportId}/pm-review", ReviewDailyReport);
        ops.MapPost("/daily-reports/{reportId}/pm-return", ReturnDailyReport);
        ops.MapPost("/daily-reports/{reportId}/pm-publish", PublishDailyReport);
        ops.MapPost("/tasks/{taskId}/acknowledge", AcknowledgeTask);
        ops.MapPost("/tasks/{taskId}/blocker", FlagTaskBlocker);
        ops.MapPost("/tasks/{taskId}/resolve-blocker", ResolveTaskBlocker);
        ops.MapPost("/tasks/{taskId}/submit-completion", SubmitTaskCompletion);
        ops.MapPost("/tasks/{taskId}/pm-return", ReturnTaskForCorrection);
        ops.MapPost("/tasks/{taskId}/pm-publish", PublishTaskToOwner);

        return app;
    }

    private static async Task<IResult> GetSupervisorOperations(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct);
        if (error is not null || actor is null || string.IsNullOrWhiteSpace(orgId)) return error ?? Results.Forbid();
        if (!await ContractorOperationsEndpoints.HasProjectAccessAsync(db, projectId, orgId, actor, ct)) return Results.Forbid();

        var isPm = actor.Role == ActorRole.ContractorPm;
        var workers = await db.Set<WorkforceMember>().AsNoTracking()
            .Where(w => w.OrgId == orgId && (w.AssignedProjectId == null || w.AssignedProjectId == projectId))
            .OrderBy(w => w.FullName)
            .ToListAsync(ct);
        var attendance = await db.Set<AttendanceRecord>().AsNoTracking().Where(a => a.ProjectId == projectId).OrderByDescending(a => a.Date).ToListAsync(ct);
        var muster = await db.Set<AttendanceMusterVerification>().AsNoTracking().Where(m => m.ProjectId == projectId).OrderByDescending(m => m.Date).ToListAsync(ct);
        var dailyReports = await db.Set<DailySiteReport>().AsNoTracking().Where(d => d.ProjectId == projectId).OrderByDescending(d => d.ReportDate).ToListAsync(ct);
        var allTasks = await db.Set<ProjectTask>().AsNoTracking().Where(t => t.ProjectId == projectId).OrderBy(t => t.TaskCode).ToListAsync(ct);
        var tasks = actor.Role == ActorRole.SiteSupervisor
            ? allTasks.Where(t => string.Equals(t.AssignedToUserId, actor.UserId, StringComparison.Ordinal)).ToList()
            : allTasks;
        var milestoneTitles = await db.Set<Milestone>().AsNoTracking()
            .Where(m => m.ProjectId == projectId)
            .ToDictionaryAsync(m => m.Id, m => m.Title, ct);
        var taskLabels = allTasks.ToDictionary(t => t.Id, t => string.IsNullOrWhiteSpace(t.TaskCode) ? t.Title : $"{t.TaskCode}: {t.Title}");

        var userIds = attendance.Select(a => a.SupervisorUserId)
            .Concat(dailyReports.Select(d => d.SiteSupervisorUserId))
            .Concat(allTasks.Where(t => t.AssignedToUserId != null).Select(t => t.AssignedToUserId!))
            .Distinct()
            .ToArray();
        var users = userIds.Length == 0
            ? new Dictionary<string, string>()
            : await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var workerById = workers.ToDictionary(w => w.Id);
        var taskDirectives = await ContractorOperationsEndpoints.LoadTaskDirectivesAsync(db, projectId, ct);

        var mappedWorkers = workers.Select(w => MapSiteWorkerDto(w, projectId, isPm)).ToArray();
        var mappedAttendance = attendance.Select(a =>
        {
            workerById.TryGetValue(a.WorkforceMemberId, out var w);
            return MapAttendanceDto(a, w, users, milestoneTitles, taskLabels);
        }).ToArray();
        var mappedMuster = muster.Select(m => MapMusterDto(m, users)).ToArray();
        var mappedReports = dailyReports.Select(d => MapDailyReportDto(d, users)).ToArray();
        var mappedTasks = tasks.Select(t => ContractorOperationsEndpoints.MapProjectTaskPublic(t, users, taskDirectives)).ToArray();

        return Results.Ok(new
        {
            workers = mappedWorkers,
            attendance = mappedAttendance,
            musterRecords = mappedMuster,
            dailyReports = mappedReports,
            tasks = mappedTasks
        });
    }

    private static async Task<IResult> RegisterSiteWorker(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct);
        if (error is not null || actor is null || string.IsNullOrWhiteSpace(orgId)) return error ?? Results.Forbid();
        if (!await ContractorOperationsEndpoints.HasProjectAccessAsync(db, projectId, orgId, actor, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var input = await http.Request.ReadFromJsonAsync<RegisterSiteWorkerInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.FullName) || string.IsNullOrWhiteSpace(input.Trade)) return Results.BadRequest();

        var dailyRateLkr = actor.Role == ActorRole.ContractorPm && input.DailyRateLkr is > 0
            ? input.DailyRateLkr.Value
            : 4800L;
        var worker = new WorkforceMember
        {
            Id = "wf_" + Guid.NewGuid().ToString("N")[..14],
            OrgId = orgId,
            AssignedProjectId = projectId,
            FullName = input.FullName.Trim(),
            TradeType = input.Trade.Trim(),
            SkillLevel = "Skilled",
            DailyWageMinorUnits = dailyRateLkr * 100L,
            Phone = input.Phone?.Trim(),
            Status = "Active",
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Set<WorkforceMember>().Add(worker);
        await db.SaveChangesAsync(ct);

        var isPm = actor.Role == ActorRole.ContractorPm;
        return Results.Created($"/v1/supervisor/projects/{projectId}/workers/{worker.Id}", MapSiteWorkerDto(worker, projectId, isPm));
    }

    private static async Task<IResult> MarkAttendance(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct);
        if (error is not null || actor is null) return error!;
        if (!await ContractorOperationsEndpoints.HasProjectAccessAsync(db, projectId, orgId, actor, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var input = await http.Request.ReadFromJsonAsync<MarkWorkerAttendanceInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.WorkerId)) return Results.BadRequest();

        var worker = await db.Set<WorkforceMember>().AsNoTracking().FirstOrDefaultAsync(w => w.Id == input.WorkerId && w.OrgId == orgId, ct);
        if (worker is null) return Results.NotFound(new { error = "Worker not found in organisation." });

        var date = DateOnly.TryParse(input.Date, out var d) ? d : DateOnly.FromDateTime(DateTime.UtcNow);
        var isPresent = !string.Equals(input.Status, "Absent", StringComparison.OrdinalIgnoreCase);
        var hoursWorked = input.Status == "Present" ? 8.0m : input.Status == "HalfDay" ? 4.0m : 0.0m;
        var overtimeHours = NormalizeOvertimeHours(hoursWorked, input.OvertimeHours);

        var existing = await db.Set<AttendanceRecord>().FirstOrDefaultAsync(
            a => a.ProjectId == projectId && a.WorkforceMemberId == input.WorkerId && a.Date == date && a.ShiftType == "Day", ct);

        if (await EnsureAttendanceMutableAsync(db, projectId, date, existing, ct) is { } lockErr)
        {
            return lockErr;
        }

        var (resolvedMilestoneId, resolvedTaskId) = await ResolveAttendanceTargetAsync(
            db, projectId, input.MilestoneId, input.TaskId, ct);

        if (existing is not null)
        {
            var prevStatus = !existing.IsPresent ? "Absent" : existing.HoursWorked >= 6m ? "Present" : "HalfDay";
            if (!string.Equals(prevStatus, input.Status, StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(input.AuditNote))
            {
                return Results.BadRequest(new { error = "Audit note is required for attendance corrections." });
            }

            existing.IsPresent = isPresent;
            existing.HoursWorked = hoursWorked;
            existing.OvertimeHours = overtimeHours;
            existing.MilestoneId = resolvedMilestoneId;
            existing.TaskId = resolvedTaskId;
            existing.SupervisorUserId = actor.UserId;
            existing.CorrectionReason = input.AuditNote?.Trim() ?? existing.CorrectionReason;
            existing.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);

            var users = await db.Users.AsNoTracking().Where(u => u.Id == actor.UserId).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
            var (mDict, tDict) = await LoadStageLabelDictionariesAsync(db, projectId, ct);
            return Results.Ok(MapAttendanceDto(existing, worker, users, mDict, tDict));
        }

        var rec = new AttendanceRecord
        {
            Id = "att_" + Guid.NewGuid().ToString("N")[..14],
            ProjectId = projectId,
            WorkforceMemberId = input.WorkerId,
            Date = date,
            IsPresent = isPresent,
            HoursWorked = hoursWorked,
            OvertimeHours = overtimeHours,
            MilestoneId = resolvedMilestoneId,
            TaskId = resolvedTaskId,
            SupervisorUserId = actor.UserId,
            CorrectionReason = input.AuditNote?.Trim(),
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Set<AttendanceRecord>().Add(rec);
        await db.SaveChangesAsync(ct);

        var uDict = await db.Users.AsNoTracking().Where(u => u.Id == actor.UserId).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var (msTitles, tkTitles) = await LoadStageLabelDictionariesAsync(db, projectId, ct);
        return Results.Created($"/v1/supervisor/projects/{projectId}/attendance/{rec.Id}", MapAttendanceDto(rec, worker, uDict, msTitles, tkTitles));
    }

    private static async Task<IResult> MarkAllPresent(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct);
        if (error is not null || actor is null || string.IsNullOrWhiteSpace(orgId)) return error ?? Results.Forbid();
        if (!await ContractorOperationsEndpoints.HasProjectAccessAsync(db, projectId, orgId, actor, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var input = await http.Request.ReadFromJsonAsync<MarkAllAttendanceInput>(ct);
        var date = DateOnly.TryParse(input?.Date, out var d) ? d : DateOnly.FromDateTime(DateTime.UtcNow);
        if (await EnsureAttendanceMutableAsync(db, projectId, date, null, ct) is { } lockErr)
        {
            return lockErr;
        }

        var workers = await db.Set<WorkforceMember>().AsNoTracking()
            .Where(w => w.OrgId == orgId && w.Status == "Active" && (w.AssignedProjectId == null || w.AssignedProjectId == projectId))
            .ToListAsync(ct);
        var existing = await db.Set<AttendanceRecord>().Where(a => a.ProjectId == projectId && a.Date == date && a.ShiftType == "Day").ToListAsync(ct);
        if (existing.Any(a => a.PayrollSettledAt is not null))
        {
            return Results.Conflict(new { error = "Attendance on this date includes shifts already settled in payroll." });
        }

        var (resolvedMilestoneId, resolvedTaskId) = await ResolveAttendanceTargetAsync(
            db, projectId, input?.MilestoneId, input?.TaskId, ct);
        var overtimeHours = NormalizeOvertimeHours(8.0m, input?.OvertimeHours ?? 0m);
        var existingByWorker = existing.ToDictionary(a => a.WorkforceMemberId);

        foreach (var w in workers)
        {
            if (existingByWorker.TryGetValue(w.Id, out var row))
            {
                row.IsPresent = true;
                row.HoursWorked = 8.0m;
                row.OvertimeHours = overtimeHours;
                row.MilestoneId = resolvedMilestoneId;
                row.TaskId = resolvedTaskId;
                row.SupervisorUserId = actor.UserId;
                row.CorrectionReason = input?.AuditNote?.Trim() ?? "Mark all present";
                row.UpdatedAt = DateTimeOffset.UtcNow;
            }
            else
            {
                var created = new AttendanceRecord
                {
                    Id = "att_" + Guid.NewGuid().ToString("N")[..14],
                    ProjectId = projectId,
                    WorkforceMemberId = w.Id,
                    Date = date,
                    IsPresent = true,
                    HoursWorked = 8.0m,
                    OvertimeHours = overtimeHours,
                    MilestoneId = resolvedMilestoneId,
                    TaskId = resolvedTaskId,
                    SupervisorUserId = actor.UserId,
                    CorrectionReason = input?.AuditNote?.Trim() ?? "Mark all present",
                    CreatedAt = DateTimeOffset.UtcNow
                };
                db.Set<AttendanceRecord>().Add(created);
                existing.Add(created);
            }
        }

        await db.SaveChangesAsync(ct);
        var uDict = await db.Users.AsNoTracking().Where(u => u.Id == actor.UserId).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var (mDict, tDict) = await LoadStageLabelDictionariesAsync(db, projectId, ct);
        var wDict = workers.ToDictionary(w => w.Id);
        return Results.Ok(new
        {
            items = existing.Select(a => MapAttendanceDto(a, wDict.TryGetValue(a.WorkforceMemberId, out var wk) ? wk : null, uDict, mDict, tDict)).ToArray()
        });
    }

    private static async Task<IResult> SubmitMusterPhoto(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct);
        if (error is not null || actor is null) return error!;
        if (!await ContractorOperationsEndpoints.HasProjectAccessAsync(db, projectId, orgId, actor, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var input = await http.Request.ReadFromJsonAsync<SubmitMusterPhotoInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.PhotoUrl)) return Results.BadRequest();

        var date = DateOnly.TryParse(input.Date, out var d) ? d : DateOnly.FromDateTime(DateTime.UtcNow);
        var existing = await db.Set<AttendanceMusterVerification>().FirstOrDefaultAsync(m => m.ProjectId == projectId && m.Date == date, ct);
        if (existing is not null)
        {
            if (existing.VerificationStatus == "VerifiedLocked") return Results.Conflict(new { error = "Morning muster is already verified and locked." });
            existing.MusterPhotoUrl = input.PhotoUrl.Trim();
            existing.VerificationStatus = "Pending";
            existing.SupervisorUserId = actor.UserId;
        }
        else
        {
            existing = new AttendanceMusterVerification
            {
                Id = "mst_" + Guid.NewGuid().ToString("N")[..14],
                ProjectId = projectId,
                Date = date,
                SupervisorUserId = actor.UserId,
                MusterPhotoUrl = input.PhotoUrl.Trim(),
                WorkerCountPresent = await db.Set<AttendanceRecord>().CountAsync(a => a.ProjectId == projectId && a.Date == date && a.IsPresent, ct),
                VerificationStatus = "Pending",
                CreatedAt = DateTimeOffset.UtcNow
            };
            db.Set<AttendanceMusterVerification>().Add(existing);
        }

        await db.SaveChangesAsync(ct);
        var uDict = await db.Users.AsNoTracking().Where(u => u.Id == actor.UserId).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return Results.Ok(MapMusterDto(existing, uDict));
    }

    private static async Task<IResult> VerifyOrFlagMuster(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;
        if (!await ContractorOperationsEndpoints.HasProjectAccessAsync(db, projectId, orgId, actor, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var input = await http.Request.ReadFromJsonAsync<VerifyMusterInput>(ct);
        if (input is null) return Results.BadRequest();

        var date = DateOnly.TryParse(input.Date, out var d) ? d : DateOnly.FromDateTime(DateTime.UtcNow);
        var muster = await db.Set<AttendanceMusterVerification>().FirstOrDefaultAsync(m => m.ProjectId == projectId && m.Date == date, ct);
        if (muster is null) return Results.NotFound();

        muster.VerificationStatus = input.Approve ? "VerifiedLocked" : "FlaggedDiscrepancy";
        muster.VerifiedByPmUserId = input.Approve ? actor.UserId : null;
        muster.VerifiedAt = DateTimeOffset.UtcNow;
        if (input.Approve)
        {
            muster.PhotoPurgedAfterVerification = true;
            muster.StorageDeleteStatus = "Purged";
            muster.StorageDeletedAt = DateTimeOffset.UtcNow;
            muster.MusterPhotoUrl = null;
        }
        await db.SaveChangesAsync(ct);

        var uDict = await db.Users.AsNoTracking().Where(u => u.Id == actor.UserId).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return Results.Ok(MapMusterDto(muster, uDict, input.PmNotes));
    }

    internal static async Task<IResult> SubmitDailySiteReport(string projectId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct);
        if (error is not null || actor is null) return error!;
        if (!await ContractorOperationsEndpoints.HasProjectAccessAsync(db, projectId, orgId, actor, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var input = await http.Request.ReadFromJsonAsync<SubmitDailySiteReportInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.SummaryOfWork)) return Results.BadRequest();

        var reportDate = DateOnly.TryParse(input.ReportDate, out var d) ? d : DateOnly.FromDateTime(DateTime.UtcNow);
        var existing = await db.Set<DailySiteReport>().FirstOrDefaultAsync(r => r.ProjectId == projectId && r.ReportDate == reportDate, ct);
        if (existing is not null && existing.Status != "Published")
        {
            existing.VersionNo++;
            existing.WeatherCondition = input.WeatherCondition;
            existing.SummaryOfWork = input.SummaryOfWork.Trim();
            existing.LabourHeadcount = input.LabourHeadcount;
            existing.MachineryOnSite = input.MachineryOnSite;
            existing.DeliveriesReceived = input.DeliveriesReceived;
            existing.DelaysOrStoppages = input.DelaysOrStoppages;
            existing.SafetyIncidents = string.IsNullOrWhiteSpace(input.SafetyIncidents) ? "None" : input.SafetyIncidents.Trim();
            existing.Photos = JsonSerializer.Serialize(input.Photos ?? [], Json);
            existing.Status = "Submitted";
            await db.SaveChangesAsync(ct);

            var uDictExisting = await db.Users.AsNoTracking().Where(u => u.Id == actor.UserId).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
            return Results.Ok(MapDailyReportDto(existing, uDictExisting));
        }

        var rec = new DailySiteReport
        {
            Id = "dsr_" + Guid.NewGuid().ToString("N")[..14],
            ProjectId = projectId,
            ReportDate = reportDate,
            WeatherCondition = input.WeatherCondition,
            SiteSupervisorUserId = actor.UserId,
            SummaryOfWork = input.SummaryOfWork.Trim(),
            LabourHeadcount = input.LabourHeadcount,
            MachineryOnSite = input.MachineryOnSite,
            DeliveriesReceived = input.DeliveriesReceived,
            DelaysOrStoppages = input.DelaysOrStoppages,
            SafetyIncidents = string.IsNullOrWhiteSpace(input.SafetyIncidents) ? "None" : input.SafetyIncidents.Trim(),
            Photos = JsonSerializer.Serialize(input.Photos ?? [], Json),
            Status = "Submitted",
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Set<DailySiteReport>().Add(rec);
        await db.SaveChangesAsync(ct);

        var uDict = await db.Users.AsNoTracking().Where(u => u.Id == actor.UserId).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return Results.Created($"/v1/supervisor/projects/{projectId}/daily-reports/{rec.Id}", MapDailyReportDto(rec, uDict));
    }

    private static async Task<IResult> ReviewDailyReport(string projectId, string reportId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;
        if (!await ContractorOperationsEndpoints.HasProjectAccessAsync(db, projectId, orgId, actor, ct)) return Results.Forbid();

        var r = await db.Set<DailySiteReport>().FirstOrDefaultAsync(d => d.Id == reportId && d.ProjectId == projectId, ct);
        if (r is null) return Results.NotFound();
        if (r.Status is "Published" or "Returned") return Results.BadRequest(new { error = $"Cannot review report in '{r.Status}' status." });

        r.Status = "InReview";
        r.ReviewedByPmUserId = actor.UserId;
        r.ReviewedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        var uDict = await db.Users.AsNoTracking().Where(u => u.Id == r.SiteSupervisorUserId || u.Id == actor.UserId).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return Results.Ok(MapDailyReportDto(r, uDict));
    }

    private static async Task<IResult> ReturnDailyReport(string projectId, string reportId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;
        if (!await ContractorOperationsEndpoints.HasProjectAccessAsync(db, projectId, orgId, actor, ct)) return Results.Forbid();

        var r = await db.Set<DailySiteReport>().FirstOrDefaultAsync(d => d.Id == reportId && d.ProjectId == projectId, ct);
        if (r is null) return Results.NotFound();
        if (r.Status == "Published") return Results.BadRequest(new { error = "Cannot return a published report." });

        var input = await http.Request.ReadFromJsonAsync<DailyReportReviewActionInput>(ct);
        var reason = input?.Reason?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(reason)) return Results.BadRequest(new { error = "Return reason is mandatory." });

        r.Status = "Returned";
        r.ReturnReason = reason;
        r.ReviewedByPmUserId = actor.UserId;
        r.ReviewedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        var uDict = await db.Users.AsNoTracking().Where(u => u.Id == r.SiteSupervisorUserId || u.Id == actor.UserId).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return Results.Ok(MapDailyReportDto(r, uDict));
    }

    private static async Task<IResult> PublishDailyReport(string projectId, string reportId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;
        if (!await ContractorOperationsEndpoints.HasProjectAccessAsync(db, projectId, orgId, actor, ct)) return Results.Forbid();

        var r = await db.Set<DailySiteReport>().FirstOrDefaultAsync(d => d.Id == reportId && d.ProjectId == projectId, ct);
        if (r is null) return Results.NotFound();
        if (r.Status is "Published" or "Returned" or "Draft") return Results.BadRequest(new { error = $"Cannot publish report in '{r.Status}' status." });

        r.Status = "Published";
        r.PublishedByPmUserId = actor.UserId;
        r.PublishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        var uDict = await db.Users.AsNoTracking().Where(u => u.Id == r.SiteSupervisorUserId || u.Id == actor.UserId).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return Results.Ok(MapDailyReportDto(r, uDict));
    }

    private static async Task MarkParentMilestoneStartedAsync(
        BuildZyncDbContext db,
        string projectId,
        string milestoneId,
        CancellationToken ct)
    {
        var ms = await db.Set<Milestone>().FirstOrDefaultAsync(m => m.Id == milestoneId && m.ProjectId == projectId, ct);
        if (ms is not null && (string.Equals(ms.Status, "Pending", StringComparison.OrdinalIgnoreCase)
                               || string.Equals(ms.Status, "Planned", StringComparison.OrdinalIgnoreCase)))
        {
            ms.Status = "InProgress";
        }
    }

    private static async Task<IResult> AcknowledgeTask(string projectId, string taskId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct);
        if (error is not null || actor is null) return error!;
        if (!await ContractorOperationsEndpoints.HasProjectAccessAsync(db, projectId, orgId, actor, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var t = await db.Set<ProjectTask>().FirstOrDefaultAsync(x => x.Id == taskId && x.ProjectId == projectId, ct);
        if (t is null) return Results.NotFound();

        t.Status = "InProgress";
        t.ActualStartDate ??= DateOnly.FromDateTime(DateTime.UtcNow);
        t.UpdatedAt = DateTimeOffset.UtcNow;
        await MarkParentMilestoneStartedAsync(db, projectId, t.MilestoneId, ct);
        await db.SaveChangesAsync(ct);
        return Results.Ok(ContractorOperationsEndpoints.MapProjectTaskPublic(t, new Dictionary<string, string>()));
    }

    private static async Task<IResult> FlagTaskBlocker(string projectId, string taskId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct);
        if (error is not null || actor is null) return error!;
        if (!await ContractorOperationsEndpoints.HasProjectAccessAsync(db, projectId, orgId, actor, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var input = await http.Request.ReadFromJsonAsync<TaskBlockerInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.Reason)) return Results.BadRequest(new { error = "Blocker reason is required." });

        var t = await db.Set<ProjectTask>().FirstOrDefaultAsync(x => x.Id == taskId && x.ProjectId == projectId, ct);
        if (t is null) return Results.NotFound();

        t.Status = "Blocked";
        t.ActualStartDate ??= DateOnly.FromDateTime(DateTime.UtcNow);
        t.OwnerIssueNote = $"[{input.Category}] {input.Reason.Trim()}";
        t.UpdatedAt = DateTimeOffset.UtcNow;
        await MarkParentMilestoneStartedAsync(db, projectId, t.MilestoneId, ct);
        db.Set<TaskStateEvent>().Add(new TaskStateEvent { Id = "tse_" + Guid.NewGuid().ToString("N")[..14], TaskId = t.Id, ProjectId = projectId, EventType = "BlockerFlagged", ToState = "Blocked", ActorUserId = actor.UserId, Reason = t.OwnerIssueNote, OccurredAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync(ct);
        return Results.Ok(ContractorOperationsEndpoints.MapProjectTaskPublic(t, new Dictionary<string, string>()));
    }

    private static async Task<IResult> ResolveTaskBlocker(string projectId, string taskId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct);
        if (error is not null || actor is null) return error!;
        if (!await ContractorOperationsEndpoints.HasProjectAccessAsync(db, projectId, orgId, actor, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var t = await db.Set<ProjectTask>().FirstOrDefaultAsync(x => x.Id == taskId && x.ProjectId == projectId, ct);
        if (t is null) return Results.NotFound();

        t.Status = "InProgress";
        t.OwnerIssueNote = null;
        t.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return Results.Ok(ContractorOperationsEndpoints.MapProjectTaskPublic(t, new Dictionary<string, string>()));
    }

    private static async Task<IResult> SubmitTaskCompletion(string projectId, string taskId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct);
        if (error is not null || actor is null) return error!;
        if (!await ContractorOperationsEndpoints.HasProjectAccessAsync(db, projectId, orgId, actor, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var t = await db.Set<ProjectTask>().FirstOrDefaultAsync(x => x.Id == taskId && x.ProjectId == projectId, ct);
        if (t is null) return Results.NotFound();

        var input = await http.Request.ReadFromJsonAsync<TaskCompletionSubmitInput>(ct);
        var photos = (input?.Photos ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).ToArray();
        var docs = (input?.Documents ?? []).Where(d => !string.IsNullOrWhiteSpace(d.Url) || !string.IsNullOrWhiteSpace(d.FileAssetId)).ToArray();

        if (input is null || (photos.Length == 0 && docs.Length == 0))
        {
            return Results.BadRequest(new { error = "At least 1 verification photo or supporting document is required." });
        }
        if (photos.Length > 4)
        {
            return Results.BadRequest(new { error = "Cannot upload more than 4 verification photos." });
        }
        if (docs.Length > 4)
        {
            return Results.BadRequest(new { error = "Cannot attach more than 4 supporting documents." });
        }

        var now = DateTimeOffset.UtcNow;
        t.Status = "ReportedComplete";
        t.CompletionPct = 100;
        t.PublishedToOwner = false;
        t.SupervisorSignedOff = true;
        t.SupervisorSignedOffAt = now;
        if (t.OwnerIssueStatus == "Returned")
        {
            t.OwnerIssueStatus = "None";
        }
        var combinedEvidence = photos
            .Concat(docs.Select(d => TaskEvidenceCodec.EncodeDocumentEntry(d.Url, d.FileName, d.MimeType, d.FileAssetId)))
            .ToArray();
        t.EvidencePhotos = JsonSerializer.Serialize(combinedEvidence, Json);
        t.OwnerIssueNote = input.Notes?.Trim() ?? t.OwnerIssueNote;
        t.UpdatedAt = now;
        t.RowVersion += 1;

        await MarkParentMilestoneStartedAsync(db, projectId, t.MilestoneId, ct);
        db.Set<TaskStateEvent>().Add(new TaskStateEvent { Id = "tse_" + Guid.NewGuid().ToString("N")[..14], TaskId = t.Id, ProjectId = projectId, EventType = "CompletionSubmitted", ToState = "ReportedComplete", ActorUserId = actor.UserId, Reason = input.Notes?.Trim(), OccurredAt = now });
        await db.SaveChangesAsync(ct);
        return Results.Ok(ContractorOperationsEndpoints.MapProjectTaskPublic(t, new Dictionary<string, string>()));
    }

    private static async Task<IResult> ReturnTaskForCorrection(string projectId, string taskId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;
        if (!await ContractorOperationsEndpoints.HasProjectAccessAsync(db, projectId, orgId, actor, ct)) return Results.Forbid();
        if (await ActiveProjectExecutionGuard.EnsureProjectActiveAsync(db, projectId, ct) is { } blocked) return blocked;

        var t = await db.Set<ProjectTask>().FirstOrDefaultAsync(x => x.Id == taskId && x.ProjectId == projectId, ct);
        if (t is null) return Results.NotFound();

        var input = await http.Request.ReadFromJsonAsync<TaskReturnInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.Reason)) return Results.BadRequest(new { error = "Return reason is mandatory." });

        t.Status = "InProgress";
        t.PublishedToOwner = false;
        t.OwnerIssueStatus = "Returned";
        t.OwnerIssueNote = input.Reason.Trim();
        t.UpdatedAt = DateTimeOffset.UtcNow;
        t.RowVersion += 1;
        await db.SaveChangesAsync(ct);
        return Results.Ok(ContractorOperationsEndpoints.MapProjectTaskPublic(t, new Dictionary<string, string>()));
    }

    private static async Task<IResult> PublishTaskToOwner(string projectId, string taskId, HttpContext http, BuildZyncDbContext db, CancellationToken ct)
    {
        var (actor, orgId, error) = await ContractorOperationsEndpoints.ResolveContractorAsync(http, db, ct, pmOnly: true);
        if (error is not null || actor is null) return error!;
        if (!await ContractorOperationsEndpoints.HasProjectAccessAsync(db, projectId, orgId, actor, ct)) return Results.Forbid();

        var t = await db.Set<ProjectTask>().FirstOrDefaultAsync(x => x.Id == taskId && x.ProjectId == projectId, ct);
        if (t is null) return Results.NotFound();

        var wasFlagged = t.OwnerIssueStatus == "Flagged";
        t.Status = wasFlagged ? "ReinspectionRequired" : "Published";
        if (wasFlagged) t.OwnerIssueStatus = "Rectified";
        else if (t.OwnerIssueStatus == "Returned") t.OwnerIssueStatus = "None";
        t.PublishedToOwner = true;
        t.PublishedByPmUserId = actor.UserId;
        t.PublishedAt = DateTimeOffset.UtcNow;
        t.UpdatedAt = DateTimeOffset.UtcNow;
        t.RowVersion += 1;
        await MarkParentMilestoneStartedAsync(db, projectId, t.MilestoneId, ct);
        await db.SaveChangesAsync(ct);
        return Results.Ok(ContractorOperationsEndpoints.MapProjectTaskPublic(t, new Dictionary<string, string>()));
    }

    private static object MapSiteWorkerDto(WorkforceMember w, string projectId, bool includeRate) => new
    {
        id = w.Id,
        projectId,
        assignedProjectId = w.AssignedProjectId,
        fullName = w.FullName,
        trade = w.TradeType,
        phone = w.Phone,
        dailyRateLkr = includeRate ? w.DailyWageMinorUnits / 100m : (decimal?)null,
        createdAt = w.CreatedAt.ToString("O")
    };

    private static decimal NormalizeOvertimeHours(decimal hoursWorked, decimal overtimeHours)
        => hoursWorked > 0m ? Math.Clamp(overtimeHours, 0m, 8m) : 0m;

    private static async Task<IResult?> EnsureAttendanceMutableAsync(
        BuildZyncDbContext db,
        string projectId,
        DateOnly date,
        AttendanceRecord? existingRecord,
        CancellationToken ct)
    {
        var isLocked = await db.Set<AttendanceMusterVerification>().AsNoTracking()
            .AnyAsync(m => m.ProjectId == projectId && m.Date == date && m.VerificationStatus == "VerifiedLocked", ct);
        if (isLocked)
        {
            return Results.Conflict(new { error = $"Attendance for {date:yyyy-MM-dd} is verified and locked by Contractor PM." });
        }

        if (existingRecord?.PayrollSettledAt is not null)
        {
            return Results.Conflict(new { error = "This attendance shift has already been settled in payroll and cannot be modified." });
        }

        return null;
    }

    private static async Task<(string? MilestoneId, string? TaskId)> ResolveAttendanceTargetAsync(
        BuildZyncDbContext db,
        string projectId,
        string? requestedMilestoneId,
        string? requestedTaskId,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(requestedTaskId))
        {
            var task = await db.Set<ProjectTask>().AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == requestedTaskId && t.ProjectId == projectId, ct);
            if (task is not null)
            {
                return (task.MilestoneId, task.Id);
            }
        }

        if (!string.IsNullOrWhiteSpace(requestedMilestoneId)
            && !string.Equals(requestedMilestoneId, "auto", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(requestedMilestoneId, "ms-general", StringComparison.OrdinalIgnoreCase))
        {
            var validMs = await db.Set<Milestone>().AsNoTracking()
                .AnyAsync(m => m.Id == requestedMilestoneId && m.ProjectId == projectId, ct);
            if (validMs)
            {
                return (requestedMilestoneId, null);
            }
        }

        var activeMsId = await db.Set<Milestone>().AsNoTracking()
            .Where(m => m.ProjectId == projectId)
            .OrderBy(m => m.Status == "InProgress" ? 0 : 1)
            .ThenBy(m => m.SequenceOrder)
            .Select(m => m.Id)
            .FirstOrDefaultAsync(ct);
        return (activeMsId, null);
    }

    private static async Task<(Dictionary<string, string> Milestones, Dictionary<string, string> Tasks)> LoadStageLabelDictionariesAsync(
        BuildZyncDbContext db,
        string projectId,
        CancellationToken ct)
    {
        var milestones = await db.Set<Milestone>().AsNoTracking()
            .Where(m => m.ProjectId == projectId)
            .ToDictionaryAsync(m => m.Id, m => m.Title, ct);
        var tasks = await db.Set<ProjectTask>().AsNoTracking()
            .Where(t => t.ProjectId == projectId)
            .ToDictionaryAsync(t => t.Id, t => string.IsNullOrWhiteSpace(t.TaskCode) ? t.Title : $"{t.TaskCode}: {t.Title}", ct);
        return (milestones, tasks);
    }

    private static object MapAttendanceDto(
        AttendanceRecord a,
        WorkforceMember? w,
        Dictionary<string, string> users,
        Dictionary<string, string> milestones,
        Dictionary<string, string> tasks)
    {
        var status = !a.IsPresent ? "Absent" : a.HoursWorked >= 6m ? "Present" : "HalfDay";
        return new
        {
            id = a.Id,
            workerId = a.WorkforceMemberId,
            workerName = w?.FullName ?? "Site Worker",
            trade = w?.TradeType ?? "General",
            projectId = a.ProjectId,
            date = a.Date.ToString("yyyy-MM-dd"),
            status,
            hoursWorked = (double)a.HoursWorked,
            overtimeHours = (double)a.OvertimeHours,
            milestoneId = a.MilestoneId,
            milestoneTitle = a.MilestoneId is not null && milestones.TryGetValue(a.MilestoneId, out var mt) ? mt : null,
            taskId = a.TaskId,
            taskTitle = a.TaskId is not null && tasks.TryGetValue(a.TaskId, out var tt) ? tt : null,
            isPayrollSettled = a.PayrollSettledAt is not null,
            payrollExpenseId = a.PayrollExpenseId,
            recordedByName = users.TryGetValue(a.SupervisorUserId, out var sn) ? sn : "Site Supervisor",
            recordedAt = (a.UpdatedAt ?? a.CreatedAt).ToString("O"),
            auditNote = a.CorrectionReason
        };
    }

    private static object MapMusterDto(AttendanceMusterVerification m, Dictionary<string, string> users, string? pmNotes = null) => new
    {
        id = m.Id,
        projectId = m.ProjectId,
        date = m.Date.ToString("yyyy-MM-dd"),
        photoUrl = m.MusterPhotoUrl ?? string.Empty,
        photoFileName = "muster.jpg",
        status = m.VerificationStatus == "VerifiedLocked" ? "VerifiedLocked" : m.VerificationStatus == "FlaggedDiscrepancy" ? "FlaggedDiscrepancy" : "PendingVerification",
        submittedAt = m.CreatedAt.ToString("O"),
        verifiedByPmName = m.VerifiedByPmUserId is not null && users.TryGetValue(m.VerifiedByPmUserId, out var pn) ? pn : null,
        verifiedAt = m.VerifiedAt?.ToString("O"),
        pmNotes,
        isPurged = m.PhotoPurgedAfterVerification
    };

    private static object MapDailyReportDto(DailySiteReport d, Dictionary<string, string> users)
    {
        string[] photos = [];
        try { photos = JsonSerializer.Deserialize<string[]>(d.Photos, Json) ?? []; } catch (JsonException) { }
        return new
        {
            id = d.Id,
            projectId = d.ProjectId,
            reportDate = d.ReportDate.ToString("yyyy-MM-dd"),
            constructionStage = "Site Execution",
            weather = d.WeatherCondition,
            weatherCondition = d.WeatherCondition,
            delayHours = 0,
            headcount = d.LabourHeadcount,
            labourHeadcount = d.LabourHeadcount,
            workSummary = d.SummaryOfWork,
            quantitiesCompleted = d.MachineryOnSite ?? "General site execution",
            machineryOnSite = d.MachineryOnSite,
            deliveriesReceived = d.DeliveriesReceived,
            blockerNotes = d.DelaysOrStoppages,
            delaysOrStoppages = d.DelaysOrStoppages,
            safetyNotes = d.SafetyIncidents,
            safetyIncidents = d.SafetyIncidents,
            photos,
            submittedByName = users.TryGetValue(d.SiteSupervisorUserId, out var sn) ? sn : "Site Supervisor",
            submittedAt = d.CreatedAt.ToString("O"),
            pmReviewStatus = d.Status,
            pmComment = d.ReturnReason,
            reviewedByName = d.ReviewedByPmUserId is not null && users.TryGetValue(d.ReviewedByPmUserId, out var rn) ? rn : null,
            reviewedAt = d.ReviewedAt?.ToString("O"),
            publishedByName = d.PublishedByPmUserId is not null && users.TryGetValue(d.PublishedByPmUserId, out var pbn) ? pbn : null,
            publishedAt = d.PublishedAt?.ToString("O"),
            version = d.VersionNo,
            history = Array.Empty<object>()
        };
    }
}
