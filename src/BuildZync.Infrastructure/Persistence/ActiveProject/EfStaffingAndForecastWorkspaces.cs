using BuildZync.Application.Abstractions;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.PlanningQuality.Forecasting;
using BuildZync.Domain.Modules.Staffing;
using Microsoft.EntityFrameworkCore;

using DbStaffAssignment = BuildZync.Domain.Modules.Organisations.StaffAssignment;
using DbStaffInvitation = BuildZync.Domain.Modules.Organisations.StaffInvitation;

namespace BuildZync.Infrastructure.Persistence.ActiveProject;

public sealed class EfStaffingWorkspace(BuildZyncDbContext db) : IStaffingWorkspace
{
    public async Task<IReadOnlyList<StaffAssignment>> ListAssignmentsAsync(
        Guid organisationId,
        Guid? projectId = null,
        CancellationToken cancellationToken = default)
    {
        var dbOrgId = await DbIdCodec.ResolveOrgIdAsync(db, organisationId, cancellationToken);
        if (dbOrgId is null)
        {
            return [];
        }

        var query = db.Set<DbStaffAssignment>().AsNoTracking()
            .Where(a => a.OrgId == dbOrgId);

        if (projectId is Guid pid)
        {
            var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, pid, cancellationToken);
            if (dbProjectId is null)
            {
                return [];
            }

            query = query.Where(a => a.ProjectId == dbProjectId);
        }

        var rows = await query
            .OrderByDescending(a => a.AssignedAt)
            .ToListAsync(cancellationToken);

        return rows.Select(MapAssignment).ToList();
    }

    public async Task<StaffAssignment?> GetAssignmentAsync(
        Guid assignmentId,
        CancellationToken cancellationToken = default)
    {
        var candidates = DbIdCodec.CandidateIds(assignmentId, "sta");
        var row = await db.Set<DbStaffAssignment>().AsNoTracking()
            .Where(a => candidates.Contains(a.Id))
            .FirstOrDefaultAsync(cancellationToken);

        return row is null ? null : MapAssignment(row);
    }

    public void SaveAssignment(StaffAssignment assignment)
    {
        ArgumentNullException.ThrowIfNull(assignment);

        EfWriteHelper.CommitSync(db, () =>
        {
            var orgId = DbIdCodec.ResolveOrgIdAsync(db, assignment.OrganisationId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(assignment.OrganisationId);
            var userId = DbIdCodec.ResolveUserIdAsync(db, assignment.UserId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(assignment.UserId);
            var projectId = DbIdCodec.ResolveProjectIdAsync(db, assignment.ProjectId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(assignment.ProjectId);
            var assignedById = DbIdCodec.ResolveUserIdAsync(db, assignment.AssignedByUserId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(assignment.AssignedByUserId);

            var candidates = DbIdCodec.CandidateIds(assignment.Id, "sta");
            var existing = db.Set<DbStaffAssignment>().FirstOrDefault(a => candidates.Contains(a.Id));
            if (existing is not null)
            {
                existing.IsActive = assignment.IsActive;
                existing.RevokedAt = assignment.RevokedAt;
                existing.AssignedRole = assignment.AssignedRole.ToString();
            }
            else
            {
                db.Set<DbStaffAssignment>().Add(new DbStaffAssignment
                {
                    Id = DbIdCodec.ToDbId(assignment.Id),
                    OrgId = orgId,
                    UserId = userId,
                    ProjectId = projectId,
                    AssignedRole = assignment.AssignedRole.ToString(),
                    AssignedByUserId = assignedById,
                    IsActive = assignment.IsActive,
                    AssignedAt = assignment.AssignedAt,
                    RevokedAt = assignment.RevokedAt
                });
            }

            var isRevoked = !assignment.IsActive || assignment.RevokedAt is not null;
            var memberships = db.Set<Domain.Modules.Projects.ProjectMembership>()
                .Where(m => m.ProjectId == projectId && m.UserId == userId)
                .ToList();
            if (isRevoked)
            {
                foreach (var mem in memberships.Where(m => m.Status == "Active"))
                {
                    mem.Status = "Revoked";
                }

                var openTasks = db.Set<Domain.Modules.Execution.ProjectTask>()
                    .Where(t => t.ProjectId == projectId
                                && t.AssignedToUserId == userId
                                && t.Status != "Completed"
                                && t.Status != "Accepted")
                    .ToList();
                foreach (var task in openTasks)
                {
                    task.AssignedToUserId = null;
                }
            }
            else if (memberships.Count == 0)
            {
                db.Set<Domain.Modules.Projects.ProjectMembership>().Add(new Domain.Modules.Projects.ProjectMembership
                {
                    Id = "pm_" + Guid.NewGuid().ToString("N")[..14],
                    ProjectId = projectId,
                    UserId = userId,
                    OrgId = orgId,
                    Role = assignment.AssignedRole.ToString(),
                    Status = "Active",
                    CreatedAt = assignment.AssignedAt
                });
            }
            else
            {
                foreach (var mem in memberships)
                {
                    mem.Status = "Active";
                }
            }
        });
    }

    public async Task<IReadOnlyList<StaffInvitation>> ListInvitationsAsync(
        Guid organisationId,
        CancellationToken cancellationToken = default)
    {
        var dbOrgId = await DbIdCodec.ResolveOrgIdAsync(db, organisationId, cancellationToken);
        if (dbOrgId is null)
        {
            return [];
        }

        var rows = await db.Set<DbStaffInvitation>().AsNoTracking()
            .Where(i => i.OrgId == dbOrgId)
            .OrderByDescending(i => i.CreatedAt)
            .ToListAsync(cancellationToken);

        return rows.Select(MapInvitation).ToList();
    }

    public async Task<StaffInvitation?> GetInvitationAsync(
        Guid invitationId,
        CancellationToken cancellationToken = default)
    {
        var candidates = DbIdCodec.CandidateIds(invitationId, "sinv");
        var row = await db.Set<DbStaffInvitation>().AsNoTracking()
            .Where(i => candidates.Contains(i.Id))
            .FirstOrDefaultAsync(cancellationToken);

        return row is null ? null : MapInvitation(row);
    }

    public void SaveInvitation(StaffInvitation invitation)
    {
        ArgumentNullException.ThrowIfNull(invitation);

        EfWriteHelper.CommitSync(db, () =>
        {
            var orgId = DbIdCodec.ResolveOrgIdAsync(db, invitation.OrganisationId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(invitation.OrganisationId);
            var invitedById = DbIdCodec.ResolveUserIdAsync(db, invitation.InvitedByUserId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(invitation.InvitedByUserId);
            var acceptedById = invitation.AcceptedUserId.HasValue
                ? DbIdCodec.ResolveUserIdAsync(db, invitation.AcceptedUserId.Value, CancellationToken.None).GetAwaiter().GetResult()
                : null;

            var candidates = DbIdCodec.CandidateIds(invitation.Id, "sinv");
            var existing = db.Set<DbStaffInvitation>().FirstOrDefault(i => candidates.Contains(i.Id));
            if (existing is not null)
            {
                existing.Status = invitation.Status.ToString();
                existing.AcceptedAt = invitation.AcceptedAt;
                existing.AcceptedUserId = acceptedById;
                existing.RevokedAt = invitation.RevokedAt;
                existing.InviteTokenHash = invitation.InviteTokenHash;
                existing.ExpiresAt = invitation.ExpiresAt;
                return;
            }

            db.Set<DbStaffInvitation>().Add(new DbStaffInvitation
            {
                Id = DbIdCodec.ToDbId(invitation.Id),
                OrgId = orgId,
                InvitedByUserId = invitedById,
                Email = invitation.Email,
                Phone = invitation.Phone,
                Role = invitation.Role.ToString(),
                FullName = invitation.FullName,
                Status = invitation.Status.ToString(),
                ExpiresAt = invitation.ExpiresAt,
                AcceptedAt = invitation.AcceptedAt,
                AcceptedUserId = acceptedById,
                CreatedAt = invitation.CreatedAt,
                InviteTokenHash = invitation.InviteTokenHash,
                RevokedAt = invitation.RevokedAt
            });
        });
    }

    private static StaffAssignment MapAssignment(DbStaffAssignment row)
    {
        var role = Enum.TryParse<StaffAssignedRole>(row.AssignedRole, ignoreCase: true, out var parsed)
            ? parsed
            : StaffAssignedRole.SiteSupervisor;
        return new StaffAssignment(
            Id: DbIdCodec.ToGuid(row.Id),
            OrganisationId: DbIdCodec.ToGuid(row.OrgId),
            UserId: DbIdCodec.ToGuid(row.UserId),
            ProjectId: DbIdCodec.ToGuid(row.ProjectId),
            AssignedRole: role,
            AssignedByUserId: DbIdCodec.ToGuid(row.AssignedByUserId),
            IsActive: row.IsActive,
            AssignedAt: row.AssignedAt,
            RevokedAt: row.RevokedAt);
    }

    private static StaffInvitation MapInvitation(DbStaffInvitation row)
    {
        var role = Enum.TryParse<StaffAssignedRole>(row.Role, ignoreCase: true, out var parsedRole)
            ? parsedRole
            : StaffAssignedRole.SiteSupervisor;
        var status = Enum.TryParse<StaffInviteStatus>(row.Status, ignoreCase: true, out var parsedStatus)
            ? parsedStatus
            : StaffInviteStatus.Pending;

        return new StaffInvitation(
            Id: DbIdCodec.ToGuid(row.Id),
            OrganisationId: DbIdCodec.ToGuid(row.OrgId),
            InvitedByUserId: DbIdCodec.ToGuid(row.InvitedByUserId),
            Email: row.Email,
            Phone: row.Phone,
            FullName: row.FullName,
            Role: role,
            Status: status,
            ExpiresAt: row.ExpiresAt,
            CreatedAt: row.CreatedAt,
            InviteTokenHash: row.InviteTokenHash,
            AcceptedAt: row.AcceptedAt,
            AcceptedUserId: string.IsNullOrWhiteSpace(row.AcceptedUserId)
                ? null
                : DbIdCodec.ToGuid(row.AcceptedUserId),
            RevokedAt: row.RevokedAt);
    }
}

public sealed class EfForecastWorkspace(BuildZyncDbContext db) : IForecastWorkspace
{
    private const string SnapshotTypeKey = "TaskForecastSnapshot";

    public async Task<IReadOnlyList<TaskForecastSnapshot>> ListAsync(
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return [];
        }

        var milestoneIds = await db.Set<Milestone>().AsNoTracking()
            .Where(m => m.ProjectId == dbProjectId)
            .Select(m => m.Id)
            .ToListAsync(cancellationToken);

        if (milestoneIds.Count == 0)
        {
            return [];
        }

        var snapshots = await db.Set<MilestoneSnapshot>().AsNoTracking()
            .Where(s => milestoneIds.Contains(s.MilestoneId) && s.SnapshotType == SnapshotTypeKey)
            .OrderBy(s => s.CreatedAt)
            .ToListAsync(cancellationToken);

        return snapshots
            .Select(s => EfJson.Deserialize<TaskForecastSnapshot>(s.SnapshotData))
            .Where(s => s is not null && s.ProjectId == projectId)
            .Cast<TaskForecastSnapshot>()
            .OrderBy(s => s.Revision.CapturedAt)
            .ThenBy(s => s.Revision.RevisionNumber)
            .ToList();
    }

    public async Task<TaskForecastSnapshot?> GetAsync(
        Guid snapshotId,
        CancellationToken cancellationToken = default)
    {
        var candidates = DbIdCodec.CandidateIds(snapshotId, "fc");
        var row = await db.Set<MilestoneSnapshot>().AsNoTracking()
            .Where(s => candidates.Contains(s.Id) && s.SnapshotType == SnapshotTypeKey)
            .FirstOrDefaultAsync(cancellationToken);

        return row is null ? null : EfJson.Deserialize<TaskForecastSnapshot>(row.SnapshotData);
    }

    public void Save(TaskForecastSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        EfWriteHelper.CommitSync(db, () =>
        {
            var projectId = DbIdCodec.ResolveProjectIdAsync(db, snapshot.ProjectId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(snapshot.ProjectId);
            var milestoneId = db.Set<Milestone>()
                .Where(m => m.ProjectId == projectId)
                .OrderBy(m => m.SequenceOrder)
                .Select(m => m.Id)
                .FirstOrDefault();

            if (milestoneId is null)
            {
                throw new InvalidOperationException($"Project {snapshot.ProjectId} has no milestone to anchor forecast snapshot.");
            }

            var recordedById = DbIdCodec.ResolveUserIdAsync(db, snapshot.Revision.CapturedByUserId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(snapshot.Revision.CapturedByUserId);

            var candidates = DbIdCodec.CandidateIds(snapshot.SnapshotId, "fc");
            var existing = db.Set<MilestoneSnapshot>().FirstOrDefault(s => candidates.Contains(s.Id));
            var json = EfJson.Serialize(snapshot);
            if (existing is not null)
            {
                existing.SnapshotData = json;
                return;
            }

            db.Set<MilestoneSnapshot>().Add(new MilestoneSnapshot
            {
                Id = DbIdCodec.ToDbId(snapshot.SnapshotId),
                MilestoneId = milestoneId,
                SnapshotType = SnapshotTypeKey,
                RecordedByUserId = recordedById,
                SnapshotData = json,
                CreatedAt = snapshot.Revision.CapturedAt
            });
        });
    }
}
