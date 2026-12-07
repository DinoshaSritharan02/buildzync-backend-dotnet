using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.FieldOperations;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations;
using BuildZync.Domain.Modules.FieldOperations.Media;
using Microsoft.EntityFrameworkCore;

using DbAttendanceRecord = BuildZync.Domain.Modules.Workforce.AttendanceRecord;
using DbDailySiteReport = BuildZync.Domain.Modules.Workforce.DailySiteReport;
using DbFileAsset = BuildZync.Domain.Modules.Administration.FileAsset;
using DbMachineryRental = BuildZync.Domain.Modules.Commercial.MachineryRental;
using DbMediaUploadIntent = BuildZync.Domain.Modules.Administration.MediaUploadIntent;
using DbProjectTask = BuildZync.Domain.Modules.Execution.ProjectTask;
using DbTaskEvidence = BuildZync.Domain.Modules.Execution.TaskEvidence;
using DbWorkforceDailyAllocation = BuildZync.Domain.Modules.Workforce.WorkforceDailyAllocation;
using DbWorkforceMember = BuildZync.Domain.Modules.Workforce.WorkforceMember;

namespace BuildZync.Infrastructure.Persistence.ActiveProject;

public sealed class EfDailyReportWorkspace(BuildZyncDbContext db) : IDailyReportWorkspace
{
    public async Task<IReadOnlyList<DailySiteReport>> ListAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (!actor.IsAssignedTo(projectId))
        {
            return [];
        }

        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return [];
        }

        var rows = await db.Set<DbDailySiteReport>().AsNoTracking()
            .Where(r => r.ProjectId == dbProjectId)
            .OrderBy(r => r.ReportDate)
            .ThenBy(r => r.VersionNo)
            .ToListAsync(cancellationToken);

        return rows.Select(MapToDomain).ToList();
    }

    public async Task<DailySiteReport?> GetByIdAsync(
        Guid projectId,
        Guid reportId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (!actor.IsAssignedTo(projectId))
        {
            return null;
        }

        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return null;
        }

        var candidates = DbIdCodec.CandidateIds(reportId, "dr");
        var row = await db.Set<DbDailySiteReport>().AsNoTracking()
            .Where(r => r.ProjectId == dbProjectId && candidates.Contains(r.Id))
            .FirstOrDefaultAsync(cancellationToken)
            ?? (await db.Set<DbDailySiteReport>().AsNoTracking()
                .Where(r => r.ProjectId == dbProjectId)
                .ToListAsync(cancellationToken))
                .FirstOrDefault(r => DbIdCodec.ToGuid(r.Id) == reportId);

        return row is null ? null : MapToDomain(row);
    }

    public async Task<DailySiteReport?> GetByDateAsync(
        Guid projectId,
        DateOnly reportDate,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (!actor.IsAssignedTo(projectId))
        {
            return null;
        }

        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return null;
        }

        var row = await db.Set<DbDailySiteReport>().AsNoTracking()
            .Where(r => r.ProjectId == dbProjectId && r.ReportDate == reportDate)
            .OrderByDescending(r => r.VersionNo)
            .FirstOrDefaultAsync(cancellationToken);

        return row is null ? null : MapToDomain(row);
    }

    public void Save(DailySiteReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        EfWriteHelper.CommitSync(db, () =>
        {
            var projectId = DbIdCodec.ResolveProjectIdAsync(db, report.ProjectId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(report.ProjectId);
            var supervisorId = DbIdCodec.ResolveUserIdAsync(db, report.SiteSupervisorUserId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(report.SiteSupervisorUserId);
            var reviewedBy = report.ReviewedByPmUserId.HasValue
                ? DbIdCodec.ResolveUserIdAsync(db, report.ReviewedByPmUserId.Value, CancellationToken.None).GetAwaiter().GetResult()
                : null;
            var publishedBy = report.PublishedByPmUserId.HasValue
                ? DbIdCodec.ResolveUserIdAsync(db, report.PublishedByPmUserId.Value, CancellationToken.None).GetAwaiter().GetResult()
                : null;

            var candidates = DbIdCodec.CandidateIds(report.Id, "dr");
            var existing = db.Set<DbDailySiteReport>().FirstOrDefault(r => candidates.Contains(r.Id));
            if (existing is not null)
            {
                existing.ReportDate = report.ReportDate;
                existing.WeatherCondition = report.WeatherCondition.ToString();
                existing.SummaryOfWork = report.SummaryOfWork;
                existing.LabourHeadcount = report.LabourHeadcount;
                existing.MachineryOnSite = report.MachineryOnSite;
                existing.DeliveriesReceived = report.DeliveriesReceived;
                existing.DelaysOrStoppages = report.DelaysOrStoppages;
                existing.SafetyIncidents = report.SafetyIncidents ?? "None";
                existing.Status = report.Status.ToString();
                existing.VersionNo = report.VersionNo;
                existing.RowVersion = report.RowVersion;
                existing.ReviewedByPmUserId = reviewedBy;
                existing.ReviewedAt = report.ReviewedAt;
                existing.PublishedByPmUserId = publishedBy;
                existing.PublishedAt = report.PublishedAt;
                existing.ReturnReason = report.ReturnReason;
                if (report.Status is DailyReportStatus.Reviewed or DailyReportStatus.Published)
                {
                    existing.PmApprovedAt ??= report.ReviewedAt ?? report.PublishedAt ?? DateTimeOffset.UtcNow;
                }
                return;
            }

            db.Set<DbDailySiteReport>().Add(new DbDailySiteReport
            {
                Id = DbIdCodec.ToDbId(report.Id),
                ProjectId = projectId,
                ReportDate = report.ReportDate,
                WeatherCondition = report.WeatherCondition.ToString(),
                SiteSupervisorUserId = supervisorId,
                SummaryOfWork = report.SummaryOfWork,
                LabourHeadcount = report.LabourHeadcount,
                MachineryOnSite = report.MachineryOnSite,
                DeliveriesReceived = report.DeliveriesReceived,
                DelaysOrStoppages = report.DelaysOrStoppages,
                SafetyIncidents = report.SafetyIncidents ?? "None",
                Photos = "[]",
                Status = report.Status.ToString(),
                PmApprovedAt = report.SubmittedAt,
                CreatedAt = report.CreatedAt,
                VersionNo = report.VersionNo,
                RowVersion = report.RowVersion,
                ReviewedByPmUserId = reviewedBy,
                ReviewedAt = report.ReviewedAt,
                PublishedAt = report.PublishedAt,
                PublishedByPmUserId = publishedBy,
                ReturnReason = report.ReturnReason
            });
        });
    }

    private static DailySiteReport MapToDomain(DbDailySiteReport row)
    {
        var status = Enum.TryParse<DailyReportStatus>(row.Status, ignoreCase: true, out var parsedStatus)
            ? parsedStatus
            : DailyReportStatus.Submitted;
        var weather = Enum.TryParse<WeatherCondition>(row.WeatherCondition, ignoreCase: true, out var parsedWeather)
            ? parsedWeather
            : WeatherCondition.SunnyClear;

        return new DailySiteReport(
            Id: DbIdCodec.ToGuid(row.Id),
            ProjectId: DbIdCodec.ToGuid(row.ProjectId),
            ReportDate: row.ReportDate,
            SiteSupervisorUserId: DbIdCodec.ToGuid(row.SiteSupervisorUserId),
            Status: status,
            WeatherCondition: weather,
            SummaryOfWork: row.SummaryOfWork,
            LabourHeadcount: row.LabourHeadcount,
            VersionNo: row.VersionNo,
            CreatedAt: row.CreatedAt,
            MachineryOnSite: row.MachineryOnSite,
            DeliveriesReceived: row.DeliveriesReceived,
            DelaysOrStoppages: row.DelaysOrStoppages,
            SafetyIncidents: row.SafetyIncidents,
            SubmittedAt: row.Status == "Draft" ? null : (row.PmApprovedAt ?? row.CreatedAt),
            RowVersion: row.RowVersion > 0 ? row.RowVersion : ExtractRowVersion(row.Photos, row.VersionNo),
            ReviewedByPmUserId: string.IsNullOrWhiteSpace(row.ReviewedByPmUserId)
                ? null
                : DbIdCodec.ToGuid(row.ReviewedByPmUserId),
            ReviewedAt: row.ReviewedAt,
            PublishedByPmUserId: string.IsNullOrWhiteSpace(row.PublishedByPmUserId)
                ? null
                : DbIdCodec.ToGuid(row.PublishedByPmUserId),
            PublishedAt: row.PublishedAt,
            ReturnReason: row.ReturnReason);
    }

    private static long ExtractRowVersion(string? photosJson, int fallbackVersion)
    {
        if (!string.IsNullOrWhiteSpace(photosJson) && photosJson.TrimStart().StartsWith('{'))
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(photosJson);
                if (doc.RootElement.TryGetProperty("rowVersion", out var rv) && rv.TryGetInt64(out var parsed) && parsed >= 1)
                {
                    return parsed;
                }
            }
            catch (System.Text.Json.JsonException)
            {
            }
        }

        return fallbackVersion;
    }
}

public sealed class EfAttendanceWorkspace(BuildZyncDbContext db) : IAttendanceWorkspace
{
    public async Task<IReadOnlyList<WorkforceMember>> ListWorkforceAsync(
        Guid organisationId,
        CancellationToken cancellationToken = default)
    {
        var dbOrgId = await DbIdCodec.ResolveOrgIdAsync(db, organisationId, cancellationToken);
        if (dbOrgId is null)
        {
            return [];
        }

        var rows = await db.Set<DbWorkforceMember>().AsNoTracking()
            .Where(m => m.OrgId == dbOrgId)
            .OrderBy(m => m.FullName)
            .ToListAsync(cancellationToken);

        return rows.Select(MapMember).ToList();
    }

    public async Task<WorkforceMember?> GetWorkforceMemberAsync(
        Guid workforceMemberId,
        CancellationToken cancellationToken = default)
    {
        var candidates = DbIdCodec.CandidateIds(workforceMemberId, "wfm");
        var row = await db.Set<DbWorkforceMember>().AsNoTracking()
            .Where(m => candidates.Contains(m.Id))
            .FirstOrDefaultAsync(cancellationToken)
            ?? (await db.Set<DbWorkforceMember>().AsNoTracking().ToListAsync(cancellationToken))
                .FirstOrDefault(m => DbIdCodec.ToGuid(m.Id) == workforceMemberId);

        return row is null ? null : MapMember(row);
    }

    public async Task<IReadOnlyList<AttendanceRecord>> ListAttendanceAsync(
        Guid projectId,
        DateOnly? date,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (!actor.IsAssignedTo(projectId))
        {
            return [];
        }

        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return [];
        }

        var query = db.Set<DbAttendanceRecord>().AsNoTracking()
            .Where(a => a.ProjectId == dbProjectId);

        if (date is DateOnly d)
        {
            query = query.Where(a => a.Date == d);
        }

        var rows = await query
            .OrderBy(a => a.Date)
            .ThenBy(a => a.WorkforceMemberId)
            .ToListAsync(cancellationToken);

        return rows.Select(MapAttendance).ToList();
    }

    public void SaveAttendance(AttendanceRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        EfWriteHelper.CommitSync(db, () =>
        {
            var projectId = DbIdCodec.ResolveProjectIdAsync(db, record.ProjectId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(record.ProjectId);
            var memberId = ResolveMemberId(record.WorkforceMemberId);
            var supervisorId = DbIdCodec.ResolveUserIdAsync(db, record.SupervisorUserId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(record.SupervisorUserId);

            var candidates = DbIdCodec.CandidateIds(record.Id, "att");
            var existing = db.Set<DbAttendanceRecord>().FirstOrDefault(a => candidates.Contains(a.Id));
            if (existing is not null)
            {
                existing.IsPresent = record.IsPresent;
                existing.HoursWorked = record.HoursWorked;
                existing.ShiftType = record.ShiftType.ToString();
                existing.CorrectionReason = record.CorrectionReason;
                existing.UpdatedAt = DateTimeOffset.UtcNow;
                return;
            }

            db.Set<DbAttendanceRecord>().Add(new DbAttendanceRecord
            {
                Id = DbIdCodec.ToDbId(record.Id),
                ProjectId = projectId,
                WorkforceMemberId = memberId,
                Date = record.Date,
                ShiftType = record.ShiftType.ToString(),
                HoursWorked = record.HoursWorked,
                IsPresent = record.IsPresent,
                SupervisorUserId = supervisorId,
                VerificationStatus = "PendingPM",
                CreatedAt = record.CreatedAt,
                CorrectionReason = record.CorrectionReason
            });
        });
    }

    public void SaveWorkforceMember(WorkforceMember member)
    {
        ArgumentNullException.ThrowIfNull(member);

        EfWriteHelper.CommitSync(db, () =>
        {
            var orgId = DbIdCodec.ResolveOrgIdAsync(db, member.OrganisationId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(member.OrganisationId);
            var candidates = DbIdCodec.CandidateIds(member.Id, "wfm");
            var existing = db.Set<DbWorkforceMember>().FirstOrDefault(m => candidates.Contains(m.Id));

            if (existing is not null)
            {
                existing.FullName = member.FullName;
                existing.TradeType = member.TradeType;
                existing.Status = member.IsActive ? "Active" : "Inactive";
                return;
            }

            db.Set<DbWorkforceMember>().Add(new DbWorkforceMember
            {
                Id = DbIdCodec.ToDbId(member.Id),
                OrgId = orgId,
                FullName = member.FullName,
                TradeType = member.TradeType,
                SkillLevel = "Skilled",
                DailyWageMinorUnits = 0L,
                Status = member.IsActive ? "Active" : "Inactive",
                CreatedAt = DateTimeOffset.UtcNow
            });
        });
    }

    public async Task<IReadOnlyList<PrivateLabourRate>> ListLabourRatesAsync(
        Guid organisationId,
        CancellationToken cancellationToken = default)
    {
        var dbOrgId = await DbIdCodec.ResolveOrgIdAsync(db, organisationId, cancellationToken);
        if (dbOrgId is null)
        {
            return [];
        }

        var rows = await db.Set<DbWorkforceMember>().AsNoTracking()
            .Where(m => m.OrgId == dbOrgId)
            .ToListAsync(cancellationToken);

        return rows
            .Select(m => new PrivateLabourRate(
                DbIdCodec.ToGuid(m.Id),
                DbIdCodec.ToGuid(m.OrgId),
                m.DailyWageMinorUnits))
            .ToList();
    }

    public void SaveLabourRate(PrivateLabourRate rate)
    {
        ArgumentNullException.ThrowIfNull(rate);

        EfWriteHelper.CommitSync(db, () =>
        {
            var candidates = DbIdCodec.CandidateIds(rate.WorkforceMemberId, "wfm");
            var member = db.Set<DbWorkforceMember>().FirstOrDefault(m => candidates.Contains(m.Id))
                ?? db.Set<DbWorkforceMember>().AsEnumerable()
                    .FirstOrDefault(m => DbIdCodec.ToGuid(m.Id) == rate.WorkforceMemberId);

            if (member is null)
            {
                throw new InvalidOperationException($"Workforce member {rate.WorkforceMemberId} was not found.");
            }

            member.DailyWageMinorUnits = rate.DailyWageMinorUnits;
        });
    }

    public async Task<IReadOnlyList<WorkforceDailyAllocation>> ListAllocationsAsync(
        Guid projectId,
        DateOnly? date,
        CancellationToken cancellationToken = default)
    {
        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return [];
        }

        var query = db.Set<DbWorkforceDailyAllocation>().AsNoTracking()
            .Where(a => a.ProjectId == dbProjectId);

        if (date is DateOnly d)
        {
            query = query.Where(a => a.DutyDate == d);
        }

        var rows = await query
            .OrderBy(a => a.DutyDate)
            .ThenBy(a => a.WorkforceMemberId)
            .ToListAsync(cancellationToken);

        return rows.Select(a =>
        {
            var shift = Enum.TryParse<ShiftType>(a.ShiftType, ignoreCase: true, out var parsed)
                ? parsed
                : ShiftType.Day;
            return new WorkforceDailyAllocation(
                Id: DbIdCodec.ToGuid(a.Id),
                ProjectId: DbIdCodec.ToGuid(a.ProjectId),
                WorkforceMemberId: DbIdCodec.ToGuid(a.WorkforceMemberId),
                TaskId: string.IsNullOrWhiteSpace(a.TaskId) ? null : DbIdCodec.ToGuid(a.TaskId),
                DutyDate: a.DutyDate,
                ShiftType: shift,
                AllocatedBySupervisorId: DbIdCodec.ToGuid(a.AllocatedBySupervisorId),
                CreatedAt: a.CreatedAt);
        }).ToList();
    }

    public void SaveAllocation(WorkforceDailyAllocation allocation)
    {
        ArgumentNullException.ThrowIfNull(allocation);

        EfWriteHelper.CommitSync(db, () =>
        {
            var projectId = DbIdCodec.ResolveProjectIdAsync(db, allocation.ProjectId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(allocation.ProjectId);
            var memberId = ResolveMemberId(allocation.WorkforceMemberId);
            var supervisorId = DbIdCodec.ResolveUserIdAsync(db, allocation.AllocatedBySupervisorId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(allocation.AllocatedBySupervisorId);
            string? taskId = null;
            if (allocation.TaskId.HasValue)
            {
                var taskCandidates = DbIdCodec.CandidateIds(allocation.TaskId.Value, "tsk");
                taskId = db.Set<DbProjectTask>().Where(t => taskCandidates.Contains(t.Id)).Select(t => t.Id).FirstOrDefault();
            }

            var candidates = DbIdCodec.CandidateIds(allocation.Id, "wda");
            var existing = db.Set<DbWorkforceDailyAllocation>().FirstOrDefault(a => candidates.Contains(a.Id));
            if (existing is not null)
            {
                existing.TaskId = taskId;
                existing.DutyDate = allocation.DutyDate;
                existing.ShiftType = allocation.ShiftType.ToString();
                return;
            }

            db.Set<DbWorkforceDailyAllocation>().Add(new DbWorkforceDailyAllocation
            {
                Id = DbIdCodec.ToDbId(allocation.Id),
                ProjectId = projectId,
                WorkforceMemberId = memberId,
                TaskId = taskId,
                DutyDate = allocation.DutyDate,
                ShiftType = allocation.ShiftType.ToString(),
                AllocatedBySupervisorId = supervisorId,
                CreatedAt = allocation.CreatedAt
            });
        });
    }

    public async Task<IReadOnlyList<MachineryRental>> ListMachineryAsync(
        Guid projectId,
        Guid organisationId,
        CancellationToken cancellationToken = default)
    {
        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        var dbOrgId = await DbIdCodec.ResolveOrgIdAsync(db, organisationId, cancellationToken);
        if (dbProjectId is null || dbOrgId is null)
        {
            return [];
        }

        var rows = await db.Set<DbMachineryRental>().AsNoTracking()
            .Where(r => r.ProjectId == dbProjectId && r.OrgId == dbOrgId)
            .OrderBy(r => r.StartDate)
            .ToListAsync(cancellationToken);

        return rows.Select(r =>
        {
            var status = Enum.TryParse<MachineryRentalStatus>(r.Status, ignoreCase: true, out var parsed)
                ? parsed
                : default;
            return new MachineryRental(
                Id: DbIdCodec.ToGuid(r.Id),
                ProjectId: DbIdCodec.ToGuid(r.ProjectId),
                OrganisationId: DbIdCodec.ToGuid(r.OrgId),
                EquipmentType: r.EquipmentType,
                SupplierVendorId: DbIdCodec.ToGuid(r.SupplierId),
                StartDate: r.StartDate,
                EndDate: r.EndDate,
                DailyRateMinorUnits: r.DailyRateMinorUnits,
                OperatorIncluded: r.OperatorIncluded,
                Status: status);
        }).ToList();
    }

    public void SaveMachinery(MachineryRental rental)
    {
        ArgumentNullException.ThrowIfNull(rental);

        EfWriteHelper.CommitSync(db, () =>
        {
            var projectId = DbIdCodec.ResolveProjectIdAsync(db, rental.ProjectId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(rental.ProjectId);
            var orgId = DbIdCodec.ResolveOrgIdAsync(db, rental.OrganisationId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(rental.OrganisationId);
            var vendorCandidates = DbIdCodec.CandidateIds(rental.SupplierVendorId, "vnd");
            var supplierId = db.Set<Domain.Modules.Procurement.ExternalVendor>()
                .Where(v => vendorCandidates.Contains(v.Id))
                .Select(v => v.Id)
                .FirstOrDefault() ?? DbIdCodec.ToDbId(rental.SupplierVendorId);

            var candidates = DbIdCodec.CandidateIds(rental.Id, "mch");
            var existing = db.Set<DbMachineryRental>().FirstOrDefault(r => candidates.Contains(r.Id));
            if (existing is not null)
            {
                existing.EquipmentType = rental.EquipmentType;
                existing.StartDate = rental.StartDate;
                existing.EndDate = rental.EndDate;
                existing.DailyRateMinorUnits = rental.DailyRateMinorUnits;
                existing.OperatorIncluded = rental.OperatorIncluded;
                existing.Status = rental.Status.ToString();
                return;
            }

            db.Set<DbMachineryRental>().Add(new DbMachineryRental
            {
                Id = DbIdCodec.ToDbId(rental.Id),
                ProjectId = projectId,
                OrgId = orgId,
                EquipmentType = rental.EquipmentType,
                SupplierId = supplierId,
                StartDate = rental.StartDate,
                EndDate = rental.EndDate,
                DailyRateMinorUnits = rental.DailyRateMinorUnits,
                TotalCostMinorUnits = 0L,
                OperatorIncluded = rental.OperatorIncluded,
                Status = rental.Status.ToString(),
                CreatedAt = DateTimeOffset.UtcNow
            });
        });
    }

    private string ResolveMemberId(Guid workforceMemberId)
    {
        var candidates = DbIdCodec.CandidateIds(workforceMemberId, "wfm");
        return db.Set<DbWorkforceMember>().AsNoTracking()
            .Where(m => candidates.Contains(m.Id))
            .Select(m => m.Id)
            .FirstOrDefault()
            ?? DbIdCodec.ToDbId(workforceMemberId);
    }

    private static WorkforceMember MapMember(DbWorkforceMember row) => new(
        Id: DbIdCodec.ToGuid(row.Id),
        OrganisationId: DbIdCodec.ToGuid(row.OrgId),
        FullName: row.FullName,
        TradeType: row.TradeType,
        IsActive: string.Equals(row.Status, "Active", StringComparison.OrdinalIgnoreCase));

    private static AttendanceRecord MapAttendance(DbAttendanceRecord row)
    {
        var shift = Enum.TryParse<ShiftType>(row.ShiftType, ignoreCase: true, out var parsed)
            ? parsed
            : ShiftType.Day;
        return new AttendanceRecord(
            Id: DbIdCodec.ToGuid(row.Id),
            ProjectId: DbIdCodec.ToGuid(row.ProjectId),
            WorkforceMemberId: DbIdCodec.ToGuid(row.WorkforceMemberId),
            Date: row.Date,
            ShiftType: shift,
            IsPresent: row.IsPresent,
            HoursWorked: row.HoursWorked,
            SupervisorUserId: DbIdCodec.ToGuid(row.SupervisorUserId),
            CreatedAt: row.CreatedAt,
            CorrectionReason: row.CorrectionReason);
    }
}

public sealed class EfEvidenceMediaWorkspace(BuildZyncDbContext db) : IEvidenceMediaWorkspace
{
    public async Task<MediaUploadIntent?> GetIntentAsync(Guid intentId, CancellationToken cancellationToken = default)
    {
        var candidates = DbIdCodec.CandidateIds(intentId, "int");
        var row = await db.Set<DbMediaUploadIntent>().AsNoTracking()
            .Where(i => candidates.Contains(i.Id))
            .FirstOrDefaultAsync(cancellationToken);

        return row is null ? null : MapIntent(row);
    }

    public async Task<FileAsset?> GetAssetAsync(Guid assetId, CancellationToken cancellationToken = default)
    {
        var candidates = DbIdCodec.CandidateIds(assetId, "fa");
        var row = await db.Set<DbFileAsset>().AsNoTracking()
            .Where(f => candidates.Contains(f.Id) && !f.StorageState.StartsWith("Intent:"))
            .FirstOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            return null;
        }

        var access = Enum.TryParse<FileAccessClass>(row.AccessClass, ignoreCase: true, out var a)
            ? a
            : FileAccessClass.ContractorPrivate;
        var storage = Enum.TryParse<FileStorageState>(row.StorageState, ignoreCase: true, out var s)
            ? s
            : FileStorageState.Active;

        return new FileAsset(
            Id: DbIdCodec.ToGuid(row.Id),
            ProjectId: string.IsNullOrWhiteSpace(row.ProjectId) ? null : DbIdCodec.ToGuid(row.ProjectId),
            OrganisationId: string.IsNullOrWhiteSpace(row.OrgId) ? null : DbIdCodec.ToGuid(row.OrgId),
            UploadedByUserId: DbIdCodec.ToGuid(row.UploadedByUserId),
            ObjectKey: row.ObjectKey,
            MimeType: row.MimeType,
            SizeBytes: row.SizeBytes,
            Sha256: row.Sha256,
            AccessClass: access,
            StorageState: storage,
            CreatedAt: row.CreatedAt);
    }

    public async Task<IReadOnlyList<TaskEvidence>> ListEvidenceForIntentAsync(
        Guid intentId,
        CancellationToken cancellationToken = default)
    {
        var intent = await GetIntentAsync(intentId, cancellationToken);
        if (intent?.CompletedFileAssetId is null)
        {
            return [];
        }

        var assetCandidates = DbIdCodec.CandidateIds(intent.CompletedFileAssetId.Value, "fa");
        var rows = await db.Set<DbTaskEvidence>().AsNoTracking()
            .Where(e => assetCandidates.Contains(e.FileAssetId))
            .ToListAsync(cancellationToken);

        return rows.Select(r => MapEvidence(r, intentId)).ToList();
    }

    public async Task<TaskEvidence?> GetEvidenceAsync(
        Guid evidenceId,
        CancellationToken cancellationToken = default)
    {
        var candidates = DbIdCodec.CandidateIds(evidenceId, "ev");
        var row = await db.Set<DbTaskEvidence>().AsNoTracking()
            .Where(e => candidates.Contains(e.Id))
            .FirstOrDefaultAsync(cancellationToken);

        return row is null ? null : MapEvidence(row, null);
    }

    public void SaveIntent(MediaUploadIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);

        EfWriteHelper.CommitSync(db, () =>
        {
            var projectId = DbIdCodec.ResolveProjectIdAsync(db, intent.ProjectId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(intent.ProjectId);
            var userId = DbIdCodec.ResolveUserIdAsync(db, intent.UploadedByUserId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(intent.UploadedByUserId);
            string? taskId = null;
            if (intent.TaskId.HasValue)
            {
                var taskCandidates = DbIdCodec.CandidateIds(intent.TaskId.Value, "tsk");
                taskId = db.Set<DbProjectTask>().Where(t => taskCandidates.Contains(t.Id)).Select(t => t.Id).FirstOrDefault();
            }

            string? completedAssetId = null;
            if (intent.CompletedFileAssetId.HasValue)
            {
                var assetCandidates = DbIdCodec.CandidateIds(intent.CompletedFileAssetId.Value, "fa");
                completedAssetId = db.Set<DbFileAsset>().Where(f => assetCandidates.Contains(f.Id)).Select(f => f.Id).FirstOrDefault();
            }

            var orgId = db.Projects.Where(p => p.Id == projectId).Select(p => p.AwardedContractorOrgId).FirstOrDefault();

            var candidates = DbIdCodec.CandidateIds(intent.Id, "int");
            var existing = db.Set<DbMediaUploadIntent>().FirstOrDefault(i => candidates.Contains(i.Id));
            if (existing is not null)
            {
                existing.Status = intent.Status.ToString();
                existing.AttemptCount = intent.AttemptCount;
                existing.IntendedMimeType = intent.IntendedMimeType;
                existing.IntendedSizeBytes = intent.IntendedSizeBytes;
                existing.TaskId = taskId ?? existing.TaskId;
                existing.CompletedFileAssetId = completedAssetId ?? existing.CompletedFileAssetId;
                return;
            }

            db.Set<DbMediaUploadIntent>().Add(new DbMediaUploadIntent
            {
                Id = DbIdCodec.ToDbId(intent.Id),
                ProjectId = projectId,
                OrgId = orgId,
                TaskId = taskId,
                UploadedByUserId = userId,
                IntendedMimeType = intent.IntendedMimeType,
                IntendedSizeBytes = intent.IntendedSizeBytes,
                Status = intent.Status.ToString(),
                AttemptCount = intent.AttemptCount,
                CompletedFileAssetId = completedAssetId,
                CreatedAt = intent.CreatedAt
            });
        });
    }

    public void SaveAsset(FileAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);

        EfWriteHelper.CommitSync(db, () =>
        {
            var projectId = asset.ProjectId.HasValue
                ? DbIdCodec.ResolveProjectIdAsync(db, asset.ProjectId.Value, CancellationToken.None).GetAwaiter().GetResult()
                : null;
            var orgId = asset.OrganisationId.HasValue
                ? DbIdCodec.ResolveOrgIdAsync(db, asset.OrganisationId.Value, CancellationToken.None).GetAwaiter().GetResult()
                : null;
            var userId = DbIdCodec.ResolveUserIdAsync(db, asset.UploadedByUserId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(asset.UploadedByUserId);

            var candidates = DbIdCodec.CandidateIds(asset.Id, "fa");
            var existing = db.Set<DbFileAsset>().FirstOrDefault(f => candidates.Contains(f.Id));
            if (existing is not null)
            {
                existing.StorageState = asset.StorageState.ToString();
                existing.AccessClass = asset.AccessClass.ToString();
                return;
            }

            db.Set<DbFileAsset>().Add(new DbFileAsset
            {
                Id = DbIdCodec.ToDbId(asset.Id),
                ProjectId = projectId,
                OrgId = orgId,
                UploadedByUserId = userId,
                ObjectKey = asset.ObjectKey,
                MimeType = asset.MimeType,
                SizeBytes = asset.SizeBytes,
                Sha256 = asset.Sha256.PadRight(64, '0')[..64],
                AccessClass = asset.AccessClass.ToString(),
                StorageState = asset.StorageState.ToString(),
                CreatedAt = asset.CreatedAt
            });
        });
    }

    public void SaveEvidence(TaskEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);

        EfWriteHelper.CommitSync(db, () =>
        {
            var projectId = DbIdCodec.ResolveProjectIdAsync(db, evidence.ProjectId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(evidence.ProjectId);
            var taskCandidates = DbIdCodec.CandidateIds(evidence.TaskId, "tsk");
            var taskId = db.Set<DbProjectTask>().Where(t => taskCandidates.Contains(t.Id)).Select(t => t.Id).FirstOrDefault()
                ?? DbIdCodec.ToDbId(evidence.TaskId);
            var assetCandidates = DbIdCodec.CandidateIds(evidence.FileAssetId, "fa");
            var assetId = db.Set<DbFileAsset>().Where(f => assetCandidates.Contains(f.Id)).Select(f => f.Id).FirstOrDefault()
                ?? DbIdCodec.ToDbId(evidence.FileAssetId);
            var submittedBy = DbIdCodec.ResolveUserIdAsync(db, evidence.SubmittedByUserId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(evidence.SubmittedByUserId);
            var publishedBy = evidence.PublishedByPmUserId.HasValue
                ? DbIdCodec.ResolveUserIdAsync(db, evidence.PublishedByPmUserId.Value, CancellationToken.None).GetAwaiter().GetResult()
                : null;

            var candidates = DbIdCodec.CandidateIds(evidence.Id, "ev");
            var existing = db.Set<DbTaskEvidence>().FirstOrDefault(e => candidates.Contains(e.Id));
            if (existing is not null)
            {
                existing.ReviewState = evidence.ReviewState.ToString();
                existing.PublishedByPmUserId = publishedBy;
                existing.PublishedAt = evidence.PublishedAt;
                return;
            }

            db.Set<DbTaskEvidence>().Add(new DbTaskEvidence
            {
                Id = DbIdCodec.ToDbId(evidence.Id),
                TaskId = taskId,
                ProjectId = projectId,
                FileAssetId = assetId,
                SubmittedByUserId = submittedBy,
                EvidenceVersion = evidence.EvidenceVersion,
                ReviewState = evidence.ReviewState.ToString(),
                PublishedByPmUserId = publishedBy,
                PublishedAt = evidence.PublishedAt,
                CreatedAt = evidence.CreatedAt
            });
        });
    }

    private static MediaUploadIntent MapIntent(DbMediaUploadIntent row)
    {
        var status = Enum.TryParse<MediaUploadIntentStatus>(row.Status, ignoreCase: true, out var parsed)
            ? parsed
            : MediaUploadIntentStatus.Pending;

        return new MediaUploadIntent(
            Id: DbIdCodec.ToGuid(row.Id),
            ProjectId: DbIdCodec.ToGuid(row.ProjectId),
            TaskId: string.IsNullOrWhiteSpace(row.TaskId) ? null : DbIdCodec.ToGuid(row.TaskId),
            UploadedByUserId: DbIdCodec.ToGuid(row.UploadedByUserId),
            IntendedMimeType: row.IntendedMimeType,
            IntendedSizeBytes: row.IntendedSizeBytes,
            Status: status,
            AttemptCount: row.AttemptCount,
            CreatedAt: row.CreatedAt,
            CompletedFileAssetId: string.IsNullOrWhiteSpace(row.CompletedFileAssetId) ? null : DbIdCodec.ToGuid(row.CompletedFileAssetId));
    }

    private static TaskEvidence MapEvidence(DbTaskEvidence row, Guid? intentId)
    {
        var review = Enum.TryParse<EvidenceReviewState>(row.ReviewState, ignoreCase: true, out var parsed)
            ? parsed
            : EvidenceReviewState.Submitted;
        return new TaskEvidence(
            Id: DbIdCodec.ToGuid(row.Id),
            TaskId: DbIdCodec.ToGuid(row.TaskId),
            ProjectId: DbIdCodec.ToGuid(row.ProjectId),
            FileAssetId: DbIdCodec.ToGuid(row.FileAssetId),
            SubmittedByUserId: DbIdCodec.ToGuid(row.SubmittedByUserId),
            EvidenceVersion: row.EvidenceVersion,
            ReviewState: review,
            CreatedAt: row.CreatedAt,
            UploadIntentId: intentId,
            PublishedByPmUserId: string.IsNullOrWhiteSpace(row.PublishedByPmUserId)
                ? null
                : DbIdCodec.ToGuid(row.PublishedByPmUserId),
            PublishedAt: row.PublishedAt);
    }
}

public sealed class EfOwnerPublishedEvidenceReadClient(BuildZyncDbContext db) : IOwnerPublishedEvidenceReadClient
{
    public async Task<IReadOnlyList<OwnerEvidenceSource>> ListAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (!actor.IsAssignedTo(projectId))
        {
            return [];
        }

        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return [];
        }

        var query = from ev in db.Set<DbTaskEvidence>().AsNoTracking()
                    join fa in db.Set<DbFileAsset>().AsNoTracking() on ev.FileAssetId equals fa.Id
                    where ev.ProjectId == dbProjectId
                    orderby ev.CreatedAt
                    select new { ev, fa.ObjectKey };

        var rows = await query.ToListAsync(cancellationToken);

        return rows.Select(r =>
        {
            var state = Enum.TryParse<EvidenceReviewState>(r.ev.ReviewState, ignoreCase: true, out var parsed)
                ? parsed
                : EvidenceReviewState.Submitted;
            return new OwnerEvidenceSource(
                EvidenceId: DbIdCodec.ToGuid(r.ev.Id),
                TaskId: DbIdCodec.ToGuid(r.ev.TaskId),
                ProjectId: DbIdCodec.ToGuid(r.ev.ProjectId),
                FileAssetId: DbIdCodec.ToGuid(r.ev.FileAssetId),
                ObjectKey: r.ObjectKey,
                ReviewState: state,
                EvidenceVersion: r.ev.EvidenceVersion,
                PublishedAt: r.ev.PublishedAt,
                InternalCaptureCostMinorUnits: null);
        }).ToList();
    }
}
