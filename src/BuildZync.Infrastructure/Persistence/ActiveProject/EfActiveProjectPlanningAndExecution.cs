using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.PlanningQuality;
using BuildZync.Contracts.Common;
using BuildZync.Contracts.Modules.ActiveProject;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.PlanningQuality.Execution;
using BuildZync.Domain.Modules.PlanningQuality.Quality;
using BuildZync.Domain.Modules.Projects;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Infrastructure.Persistence.ActiveProject;

public sealed class EfActiveProjectReadClient(BuildZyncDbContext db) : IActiveProjectReadClient
{
    public async Task<ActiveProjectSnapshotDto?> GetSnapshotAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (actor is null || actor.UserId == Guid.Empty || actor.Role == ActorRole.PlatformAdmin)
        {
            return null;
        }

        if (!actor.IsAssignedTo(projectId))
        {
            return null;
        }

        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return null;
        }

        var project = await db.Projects.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == dbProjectId, cancellationToken);
        if (project is null)
        {
            return null;
        }

        var milestones = await db.Set<Milestone>().AsNoTracking()
            .Where(m => m.ProjectId == dbProjectId)
            .OrderBy(m => m.SequenceOrder)
            .ToListAsync(cancellationToken);

        var tasks = await db.Set<ProjectTask>().AsNoTracking()
            .Where(t => t.ProjectId == dbProjectId)
            .Select(t => new { t.CompletionPct, t.PublishedToOwner, t.OwnerAccepted })
            .ToListAsync(cancellationToken);

        var reportedPct = tasks.Count == 0 ? 0 : (int)Math.Round(tasks.Average(t => t.CompletionPct));
        var publishedTasks = tasks.Where(t => t.PublishedToOwner).ToList();
        var publishedPct = publishedTasks.Count == 0 ? 0 : (int)Math.Round(publishedTasks.Average(t => t.CompletionPct));
        var acceptedTasks = tasks.Where(t => t.OwnerAccepted).ToList();
        var acceptedPct = acceptedTasks.Count == 0 ? 0 : (int)Math.Round(acceptedTasks.Average(t => t.CompletionPct));

        var memberships = await db.Set<ProjectMembership>().AsNoTracking()
            .Where(m => m.ProjectId == dbProjectId && m.Status == "Active")
            .ToListAsync(cancellationToken);

        var staffAssignments = await db.Set<StaffAssignment>().AsNoTracking()
            .Where(s => s.ProjectId == dbProjectId && s.IsActive && s.RevokedAt == null)
            .ToListAsync(cancellationToken);

        var pmMembership = memberships.FirstOrDefault(m =>
            string.Equals(m.Role, AccountCategories.ContractorPm, StringComparison.OrdinalIgnoreCase)
            || string.Equals(m.Role, "ContractorPM", StringComparison.OrdinalIgnoreCase));

        string? pmUserId = pmMembership?.UserId;
        if (pmUserId is null && !string.IsNullOrWhiteSpace(project.AwardedContractorOrgId))
        {
            pmUserId = await db.Users.AsNoTracking()
                .Where(u => u.OrganisationId == project.AwardedContractorOrgId
                    && u.AccountCategory == AccountCategories.ContractorPm)
                .Select(u => u.Id)
                .FirstOrDefaultAsync(cancellationToken);
        }

        var supervisorId = staffAssignments
            .Where(s => string.Equals(s.AssignedRole, AccountCategories.SiteSupervisor, StringComparison.OrdinalIgnoreCase)
                || string.Equals(s.AssignedRole, "SiteSupervisor", StringComparison.OrdinalIgnoreCase))
            .Select(s => s.UserId)
            .FirstOrDefault()
            ?? memberships.FirstOrDefault(m =>
                string.Equals(m.Role, AccountCategories.SiteSupervisor, StringComparison.OrdinalIgnoreCase))?.UserId;

        var contractValue = actor.Role == ActorRole.SiteSupervisor
            ? null
            : MoneyAmountDto.Lkr(project.ApprovedContractMinorUnits);

        var milestoneSummaries = milestones
            .Select(m => new ActiveMilestoneSummaryDto(
                DbIdCodec.ToGuid(m.Id),
                m.Title,
                m.Status,
                m.SequenceOrder))
            .ToList();

        return new ActiveProjectSnapshotDto(
            ProjectId: DbIdCodec.ToGuid(project.Id),
            Title: project.Title,
            District: project.District,
            LifecycleStatus: project.Status,
            OrganisationId: DbIdCodec.ToGuid(project.AwardedContractorOrgId),
            OwnerUserId: DbIdCodec.ToGuid(project.OwnerUserId),
            ContractorPmUserId: DbIdCodec.ToGuid(pmUserId),
            AssignedSupervisorUserId: DbIdCodec.ToGuid(supervisorId),
            ContractValue: contractValue,
            ReportedProgressPercent: reportedPct,
            PublishedProgressPercent: publishedPct,
            OwnerAcceptedProgressPercent: acceptedPct,
            Milestones: milestoneSummaries);
    }
}

public sealed class EfTaskPlanningReadClient(BuildZyncDbContext db) : ITaskPlanningReadClient
{
    public async Task<IReadOnlyList<TaskPlanningSource>> ListTasksAsync(
        Guid projectId,
        Guid milestoneId,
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

        var tasks = await db.Set<ProjectTask>().AsNoTracking()
            .Where(t => t.ProjectId == dbProjectId)
            .OrderBy(t => t.TaskCode)
            .ToListAsync(cancellationToken);

        return tasks
            .Where(t => DbIdCodec.ToGuid(t.MilestoneId) == milestoneId)
            .Select(MapToSource)
            .ToList();
    }

    public async Task<TaskPlanningSource?> GetTaskAsync(
        Guid projectId,
        Guid milestoneId,
        Guid taskId,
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

        var tasks = await db.Set<ProjectTask>().AsNoTracking()
            .Where(t => t.ProjectId == dbProjectId)
            .ToListAsync(cancellationToken);

        var match = tasks.FirstOrDefault(t =>
            DbIdCodec.ToGuid(t.MilestoneId) == milestoneId
            && DbIdCodec.ToGuid(t.Id) == taskId);

        return match is null ? null : MapToSource(match);
    }

    public async Task<TaskPlanningSource?> GetTaskByIdAsync(
        Guid projectId,
        Guid taskId,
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

        var candidates = DbIdCodec.CandidateIds(taskId, "tsk");
        var match = await db.Set<ProjectTask>().AsNoTracking()
            .Where(t => t.ProjectId == dbProjectId && candidates.Contains(t.Id))
            .FirstOrDefaultAsync(cancellationToken);

        if (match is null)
        {
            var projectTasks = await db.Set<ProjectTask>().AsNoTracking()
                .Where(t => t.ProjectId == dbProjectId)
                .ToListAsync(cancellationToken);
            match = projectTasks.FirstOrDefault(t => DbIdCodec.ToGuid(t.Id) == taskId);
        }

        return match is null ? null : MapToSource(match);
    }

    public async Task<TaskPlanningSource?> MarkPublishedToOwnerAsync(
        Guid projectId,
        Guid taskId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (actor.Role != ActorRole.ContractorPm || !actor.IsAssignedTo(projectId))
        {
            return null;
        }

        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return null;
        }

        var candidates = DbIdCodec.CandidateIds(taskId, "tsk");
        var entity = await db.Set<ProjectTask>()
            .Where(t => t.ProjectId == dbProjectId && candidates.Contains(t.Id))
            .FirstOrDefaultAsync(cancellationToken);

        if (entity is null)
        {
            var projectTasks = await db.Set<ProjectTask>()
                .Where(t => t.ProjectId == dbProjectId)
                .ToListAsync(cancellationToken);
            entity = projectTasks.FirstOrDefault(t => DbIdCodec.ToGuid(t.Id) == taskId);
        }

        if (entity is null)
        {
            return null;
        }

        var dbActorId = await DbIdCodec.ResolveUserIdAsync(db, actor.UserId, cancellationToken);
        entity.PublishedToOwner = true;
        entity.PublishedAt ??= DateTimeOffset.UtcNow;
        if (dbActorId is not null)
        {
            entity.PublishedByPmUserId = dbActorId;
        }
        entity.UpdatedAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();

        return MapToSource(entity);
    }

    private static TaskPlanningSource MapToSource(ProjectTask task) => new(
        TaskId: DbIdCodec.ToGuid(task.Id),
        ProjectId: DbIdCodec.ToGuid(task.ProjectId),
        MilestoneId: DbIdCodec.ToGuid(task.MilestoneId),
        TaskCode: task.TaskCode,
        Title: task.Title,
        Status: task.Status,
        CompletionPct: task.CompletionPct,
        PublishedToOwner: task.PublishedToOwner,
        AssignedToUserId: string.IsNullOrWhiteSpace(task.AssignedToUserId)
            ? null
            : DbIdCodec.ToGuid(task.AssignedToUserId),
        InternalLabourRateMinorUnits: null,
        InternalCostMinorUnits: null,
        WageTotalMinorUnits: null,
        MarginMinorUnits: null);
}

public sealed class EfTaskExecutionWorkspace(BuildZyncDbContext db) : ITaskExecutionWorkspace
{
    public async Task<TaskExecutionState?> GetAsync(
        Guid projectId,
        Guid taskId,
        CancellationToken cancellationToken = default)
    {
        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return null;
        }

        var candidates = DbIdCodec.CandidateIds(taskId, "tsk");
        var entity = await db.Set<ProjectTask>().AsNoTracking()
            .Where(t => t.ProjectId == dbProjectId && candidates.Contains(t.Id))
            .FirstOrDefaultAsync(cancellationToken);

        if (entity is null)
        {
            var projectTasks = await db.Set<ProjectTask>().AsNoTracking()
                .Where(t => t.ProjectId == dbProjectId)
                .ToListAsync(cancellationToken);
            entity = projectTasks.FirstOrDefault(t => DbIdCodec.ToGuid(t.Id) == taskId);
        }

        if (entity is null)
        {
            return null;
        }

        var status = Enum.TryParse<ProjectTaskStatus>(entity.Status, ignoreCase: true, out var parsed)
            ? parsed
            : ProjectTaskStatus.NotStarted;

        return new TaskExecutionState(
            TaskId: DbIdCodec.ToGuid(entity.Id),
            ProjectId: DbIdCodec.ToGuid(entity.ProjectId),
            MilestoneId: DbIdCodec.ToGuid(entity.MilestoneId),
            AssignedToUserId: string.IsNullOrWhiteSpace(entity.AssignedToUserId)
                ? null
                : DbIdCodec.ToGuid(entity.AssignedToUserId),
            Status: status,
            CompletionPct: entity.CompletionPct,
            RowVersion: entity.RowVersion);
    }

    public void Save(TaskExecutionState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        EfWriteHelper.CommitSync(db, () =>
        {
            var projectId = DbIdCodec.ResolveProjectIdAsync(db, state.ProjectId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(state.ProjectId);
            var candidates = DbIdCodec.CandidateIds(state.TaskId, "tsk");
            var existing = db.Set<ProjectTask>()
                .FirstOrDefault(t => t.ProjectId == projectId && candidates.Contains(t.Id))
                ?? db.Set<ProjectTask>().Where(t => t.ProjectId == projectId).AsEnumerable()
                    .FirstOrDefault(t => DbIdCodec.ToGuid(t.Id) == state.TaskId);

            string? assignedDbUserId = null;
            if (state.AssignedToUserId.HasValue)
            {
                assignedDbUserId = DbIdCodec.ResolveUserIdAsync(db, state.AssignedToUserId.Value, CancellationToken.None)
                    .GetAwaiter().GetResult();
            }

            if (existing is not null)
            {
                existing.AssignedToUserId = assignedDbUserId;
                existing.Status = state.Status.ToString();
                existing.CompletionPct = state.CompletionPct;
                existing.RowVersion = state.RowVersion;
                existing.UpdatedAt = DateTimeOffset.UtcNow;
                return;
            }

            var milestone = db.Set<Milestone>()
                .FirstOrDefault(m => m.ProjectId == projectId && DbIdCodec.CandidateIds(state.MilestoneId, "ms").Contains(m.Id))
                ?? db.Set<Milestone>().Where(m => m.ProjectId == projectId).AsEnumerable()
                    .FirstOrDefault(m => DbIdCodec.ToGuid(m.Id) == state.MilestoneId);

            var workPackageId = milestone?.WorkPackageId
                ?? db.Set<WorkPackage>().Where(w => w.ProjectId == projectId).Select(w => w.Id).FirstOrDefault();

            if (milestone is null || workPackageId is null)
            {
                throw new InvalidOperationException("Milestone or work package does not exist for project.");
            }

            var now = DateTimeOffset.UtcNow;
            db.Set<ProjectTask>().Add(new ProjectTask
            {
                Id = DbIdCodec.ToDbId(state.TaskId),
                ProjectId = projectId,
                MilestoneId = milestone.Id,
                WorkPackageId = workPackageId,
                TaskCode = $"TSK-{state.TaskId.ToString("N")[..6].ToUpperInvariant()}",
                Title = "Project Task",
                AssignedToUserId = assignedDbUserId,
                Status = state.Status.ToString(),
                PlannedStartDate = DateOnly.FromDateTime(now.UtcDateTime),
                PlannedEndDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(7)),
                CompletionPct = state.CompletionPct,
                CreatedAt = now,
                UpdatedAt = now,
                RowVersion = state.RowVersion
            });
        });
    }
}

public sealed class EfMilestoneExecutionWorkspace(BuildZyncDbContext db) : IMilestoneExecutionWorkspace
{
    public async Task<MilestoneExecutionState?> GetAsync(
        Guid projectId,
        Guid milestoneId,
        CancellationToken cancellationToken = default)
    {
        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return null;
        }

        var candidates = DbIdCodec.CandidateIds(milestoneId, "ms");
        var entity = await db.Set<Milestone>().AsNoTracking()
            .Where(m => m.ProjectId == dbProjectId && candidates.Contains(m.Id))
            .FirstOrDefaultAsync(cancellationToken);

        if (entity is null)
        {
            var projectMilestones = await db.Set<Milestone>().AsNoTracking()
                .Where(m => m.ProjectId == dbProjectId)
                .ToListAsync(cancellationToken);
            entity = projectMilestones.FirstOrDefault(m => DbIdCodec.ToGuid(m.Id) == milestoneId);
        }

        if (entity is null)
        {
            return null;
        }

        var status = Enum.TryParse<MilestoneStatus>(entity.Status, ignoreCase: true, out var parsed)
            ? parsed
            : MilestoneStatus.NotStarted;

        return new MilestoneExecutionState(
            MilestoneId: DbIdCodec.ToGuid(entity.Id),
            ProjectId: DbIdCodec.ToGuid(entity.ProjectId),
            Status: status,
            IsLocked: entity.IsLocked,
            RowVersion: entity.RowVersion);
    }

    public void Save(MilestoneExecutionState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        EfWriteHelper.CommitSync(db, () =>
        {
            var projectId = DbIdCodec.ResolveProjectIdAsync(db, state.ProjectId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(state.ProjectId);
            var candidates = DbIdCodec.CandidateIds(state.MilestoneId, "ms");
            var existing = db.Set<Milestone>()
                .FirstOrDefault(m => m.ProjectId == projectId && candidates.Contains(m.Id))
                ?? db.Set<Milestone>().Where(m => m.ProjectId == projectId).AsEnumerable()
                    .FirstOrDefault(m => DbIdCodec.ToGuid(m.Id) == state.MilestoneId);

            if (existing is null)
            {
                throw new InvalidOperationException($"Milestone {state.MilestoneId} was not found.");
            }

            existing.Status = state.Status.ToString();
            existing.IsLocked = state.IsLocked;
            existing.RowVersion = state.RowVersion;
            if (state.Status == MilestoneStatus.CompletedAccepted && existing.ApprovedByOwnerAt is null)
            {
                existing.ApprovedByOwnerAt = DateTimeOffset.UtcNow;
            }
        });
    }
}

public sealed class EfTaskQualityIssueWorkspace(BuildZyncDbContext db) : ITaskQualityIssueWorkspace
{
    public TaskQualityIssueState GetOrCreate(
        Guid taskId,
        Guid projectId,
        Guid milestoneId,
        bool publishedToOwner)
    {
        return Get(taskId) ?? TaskQualityIssueState.Healthy(taskId, projectId, milestoneId, publishedToOwner);
    }

    public TaskQualityIssueState? Get(Guid taskId)
    {
        var candidates = DbIdCodec.CandidateIds(taskId, "tsk");
        var task = db.Set<ProjectTask>().AsNoTracking()
            .FirstOrDefault(t => candidates.Contains(t.Id))
            ?? db.Set<ProjectTask>().AsNoTracking().AsEnumerable()
                .FirstOrDefault(t => DbIdCodec.ToGuid(t.Id) == taskId);

        if (task is null)
        {
            return null;
        }

        var defects = db.Set<Domain.Modules.Execution.TaskDefectEvent>().AsNoTracking()
            .Where(d => d.TaskId == task.Id)
            .OrderByDescending(d => d.RoundNo)
            .ThenByDescending(d => d.CreatedAt)
            .ToList();

        return MapQualityState(task, defects);
    }

    public IReadOnlyList<TaskQualityIssueState> ListForProject(Guid projectId)
    {
        var dbProjectId = DbIdCodec.ResolveProjectIdAsync(db, projectId, CancellationToken.None).GetAwaiter().GetResult();
        if (dbProjectId is null)
        {
            return [];
        }

        var tasks = db.Set<ProjectTask>().AsNoTracking()
            .Where(t => t.ProjectId == dbProjectId)
            .ToList();

        var defectsByTask = db.Set<Domain.Modules.Execution.TaskDefectEvent>().AsNoTracking()
            .Where(d => d.ProjectId == dbProjectId)
            .OrderByDescending(d => d.RoundNo)
            .ThenByDescending(d => d.CreatedAt)
            .ToList()
            .GroupBy(d => d.TaskId)
            .ToDictionary(g => g.Key, g => g.ToList());

        return tasks.Select(t =>
        {
            defectsByTask.TryGetValue(t.Id, out var taskDefects);
            return MapQualityState(t, taskDefects ?? []);
        }).ToList();
    }

    public void Save(TaskQualityIssueState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        EfWriteHelper.CommitSync(db, () =>
        {
            var candidates = DbIdCodec.CandidateIds(state.TaskId, "tsk");
            var task = db.Set<ProjectTask>().FirstOrDefault(t => candidates.Contains(t.Id))
                ?? db.Set<ProjectTask>().AsEnumerable().FirstOrDefault(t => DbIdCodec.ToGuid(t.Id) == state.TaskId);

            if (task is null)
            {
                return;
            }

            task.OwnerIssueStatus = state.IssueStatus.ToString();
            task.OwnerIssueNote = state.LatestIssueNote;
            task.OwnerIssueFlaggedAt = state.FlaggedAt;
            task.OwnerAccepted = state.OwnerAccepted;
            task.PublishedToOwner = state.PublishedToOwner;
            if (state.OwnerAccepted && task.OwnerAcceptedAt is null)
            {
                task.OwnerAcceptedAt = DateTimeOffset.UtcNow;
            }

            if (state.RectificationTaskId.HasValue)
            {
                var rectCandidates = DbIdCodec.CandidateIds(state.RectificationTaskId.Value, "tsk");
                var rectExists = db.Set<ProjectTask>().Any(t => rectCandidates.Contains(t.Id));
                if (rectExists)
                {
                    task.RectificationSubtaskId = db.Set<ProjectTask>()
                        .Where(t => rectCandidates.Contains(t.Id))
                        .Select(t => t.Id)
                        .First();
                }
            }

            task.UpdatedAt = DateTimeOffset.UtcNow;

            var latestRound = db.Set<Domain.Modules.Execution.TaskDefectEvent>()
                .Where(d => d.TaskId == task.Id)
                .Select(d => (int?)d.RoundNo)
                .Max() ?? 0;

            if (state.RoundNo > latestRound || state.RectificationEvidenceRepublished)
            {
                var actorUserId = db.Users.AsNoTracking().Select(u => u.Id).FirstOrDefault();
                if (actorUserId is not null)
                {
                    var eventType = state.IssueStatus switch
                    {
                        OwnerIssueStatus.Flagged => "Flagged",
                        OwnerIssueStatus.Rectifying => state.RectificationEvidenceRepublished
                            ? "RectificationRepublished"
                            : "Rectifying",
                        OwnerIssueStatus.Resolved => "Resolved",
                        _ => "Updated"
                    };

                    db.Set<Domain.Modules.Execution.TaskDefectEvent>().Add(new Domain.Modules.Execution.TaskDefectEvent
                    {
                        Id = Guid.NewGuid().ToString("D"),
                        TaskId = task.Id,
                        ProjectId = task.ProjectId,
                        RoundNo = state.RoundNo,
                        EventType = eventType,
                        ActorUserId = actorUserId,
                        IssueNote = state.LatestIssueNote,
                        RectificationTaskId = task.RectificationSubtaskId,
                        CreatedAt = DateTimeOffset.UtcNow
                    });
                }
            }
        });
    }

    private static TaskQualityIssueState MapQualityState(
        ProjectTask task,
        IReadOnlyList<Domain.Modules.Execution.TaskDefectEvent> defects)
    {
        var issueStatus = Enum.TryParse<OwnerIssueStatus>(task.OwnerIssueStatus, ignoreCase: true, out var parsed)
            ? parsed
            : OwnerIssueStatus.None;

        var latestDefect = defects.FirstOrDefault();
        var roundNo = latestDefect?.RoundNo ?? (issueStatus == OwnerIssueStatus.None ? 0 : 1);
        var republished = defects.Any(d =>
            d.RoundNo == roundNo
            && string.Equals(d.EventType, "RectificationRepublished", StringComparison.OrdinalIgnoreCase));

        return new TaskQualityIssueState(
            TaskId: DbIdCodec.ToGuid(task.Id),
            ProjectId: DbIdCodec.ToGuid(task.ProjectId),
            MilestoneId: DbIdCodec.ToGuid(task.MilestoneId),
            PublishedToOwner: task.PublishedToOwner,
            OwnerAccepted: task.OwnerAccepted,
            IssueStatus: issueStatus,
            RoundNo: roundNo,
            RectificationTaskId: string.IsNullOrWhiteSpace(task.RectificationSubtaskId)
                ? null
                : DbIdCodec.ToGuid(task.RectificationSubtaskId),
            RectificationEvidenceRepublished: republished,
            FlaggedAt: task.OwnerIssueFlaggedAt,
            LatestIssueNote: task.OwnerIssueNote);
    }
}
