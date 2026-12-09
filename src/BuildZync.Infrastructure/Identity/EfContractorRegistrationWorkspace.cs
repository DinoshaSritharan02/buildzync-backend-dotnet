using BuildZync.Application.Identity.Onboarding;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Infrastructure.Identity;

public sealed class EfContractorRegistrationWorkspace(BuildZyncDbContext dbContext) : IContractorRegistrationWorkspace
{
    public Task<bool> EmailExistsAsync(string normalizedEmail, CancellationToken cancellationToken = default) =>
        dbContext.Users.AsNoTracking().AnyAsync(u => u.Email.ToLower() == normalizedEmail, cancellationToken);

    public Task<bool> BusinessRegNoExistsAsync(string normalizedBrn, CancellationToken cancellationToken = default) =>
        dbContext.Organisations.AsNoTracking().AnyAsync(o => o.BusinessRegNo.ToLower() == normalizedBrn.ToLower(), cancellationToken);

    public Task<User?> FindUserByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default) =>
        dbContext.Users.SingleOrDefaultAsync(u => u.Email.ToLower() == normalizedEmail, cancellationToken);

    public Task<User?> FindUserByIdAsync(string userId, CancellationToken cancellationToken = default) =>
        dbContext.Users.SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);

    public Task<Organisation?> FindOrganisationByIdAsync(string organisationId, CancellationToken cancellationToken = default) =>
        dbContext.Organisations.AsNoTracking().SingleOrDefaultAsync(o => o.Id == organisationId, cancellationToken);

    public async Task<IReadOnlyList<string>> FindAssignedProjectIdsAsync(
        string userId,
        string? organisationId,
        CancellationToken cancellationToken = default)
    {
        var staffProjectIds = await dbContext.Set<StaffAssignment>()
            .AsNoTracking()
            .Where(a => a.UserId == userId && a.IsActive && a.RevokedAt == null)
            .Select(a => a.ProjectId)
            .ToListAsync(cancellationToken);

        var taskProjectIds = await dbContext.Set<BuildZync.Domain.Modules.Execution.ProjectTask>()
            .AsNoTracking()
            .Where(t => t.AssignedToUserId == userId)
            .Select(t => t.ProjectId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var combinedIds = staffProjectIds
            .Concat(taskProjectIds)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (combinedIds.Length > 0 || string.IsNullOrWhiteSpace(organisationId))
        {
            return combinedIds;
        }

        return await dbContext.Projects
            .AsNoTracking()
            .Where(p => p.OwnerUserId == userId)
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<AuthChallenge?> FindLatestUnconsumedChallengeAsync(
        string userId,
        string purpose,
        CancellationToken cancellationToken = default)
    {
        var candidates = await dbContext.Set<AuthChallenge>()
            .Where(c => c.UserId == userId && c.Purpose == purpose && c.ConsumedAt == null)
            .ToListAsync(cancellationToken);

        return candidates.OrderByDescending(c => c.CreatedAt).FirstOrDefault();
    }

    public Task<AuthChallenge?> FindChallengeByIdAsync(
        string challengeId,
        CancellationToken cancellationToken = default) =>
        dbContext.Set<AuthChallenge>().SingleOrDefaultAsync(c => c.Id == challengeId, cancellationToken);

    public async Task<IReadOnlyList<UserExternalIdentity>> FindLinkedIdentitiesAsync(
        string userId,
        CancellationToken cancellationToken = default) =>
        await dbContext.Set<UserExternalIdentity>()
            .AsNoTracking()
            .Where(x => x.UserId == userId)
            .OrderByDescending(x => x.LinkedAt)
            .ToListAsync(cancellationToken);

    public Task<UserExternalIdentity?> FindLinkedIdentityByIdAsync(
        string userId,
        string identityId,
        CancellationToken cancellationToken = default) =>
        dbContext.Set<UserExternalIdentity>()
            .SingleOrDefaultAsync(x => x.Id == identityId && x.UserId == userId, cancellationToken);

    public void RemoveLinkedIdentity(UserExternalIdentity identity) =>
        dbContext.Set<UserExternalIdentity>().Remove(identity);

    public async Task PersistPendingRegistrationAsync(
        User user,
        Organisation organisation,
        OrganisationMembership membership,
        AuthChallenge challenge,
        CancellationToken cancellationToken = default)
    {
        await using var tx = dbContext.Database.IsRelational()
            ? await dbContext.Database.BeginTransactionAsync(cancellationToken)
            : null;

        // Break bidirectional FK (users.organisation_id <-> organisations.owner_pm_user_id)
        // by inserting User first without OrganisationId, then linking after Organisation insert.
        var targetOrganisationId = user.OrganisationId ?? organisation.Id;
        user.OrganisationId = null;

        dbContext.Users.Add(user);
        await dbContext.SaveChangesAsync(cancellationToken);

        dbContext.Organisations.Add(organisation);
        dbContext.Set<OrganisationMembership>().Add(membership);
        dbContext.Set<AuthChallenge>().Add(challenge);
        dbContext.Set<BuildZync.Domain.Modules.Administration.VerificationRequest>().Add(
            new BuildZync.Domain.Modules.Administration.VerificationRequest
            {
                Id = "ver_" + Guid.NewGuid().ToString("N")[..16],
                OrgId = organisation.Id,
                SubmittedByUserId = user.Id,
                CidaCertificateFileUrl = "pending_upload",
                BrnDocumentUrl = "pending_upload",
                Status = "PendingReview",
                ChecklistState = """{"rowVersion":1,"evidenceVersion":0,"files":[],"checklist":[{"code":"CHK-BRN","label":"Business Registration Valid","description":"Verify Registrar of Companies BR document.","checked":false,"notes":""},{"code":"CHK-CIDA","label":"CIDA Registration Grade Confirmed","description":"Verify CIDA grade and certificate expiry.","checked":false,"notes":""},{"code":"CHK-TAX","label":"Tax Compliance Verified","description":"Verify TIN / tax clearance status.","checked":false,"notes":""},{"code":"CHK-ID","label":"PM Identity & Authorisation","description":"Confirm signatory identity and company authority.","checked":false,"notes":""}]}""",
                CreatedAt = organisation.CreatedAt
            });
        await dbContext.SaveChangesAsync(cancellationToken);

        user.OrganisationId = targetOrganisationId;
        await dbContext.SaveChangesAsync(cancellationToken);

        if (tx is not null)
        {
            await tx.CommitAsync(cancellationToken);
        }
    }

    public async Task PersistPendingOwnerRegistrationAsync(
        User user,
        AuthChallenge challenge,
        CancellationToken cancellationToken = default)
    {
        dbContext.Users.Add(user);
        dbContext.Set<AuthChallenge>().Add(challenge);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public Task AddChallengeAsync(AuthChallenge challenge, CancellationToken cancellationToken = default)
    {
        dbContext.Set<AuthChallenge>().Add(challenge);
        return Task.CompletedTask;
    }

    public async Task AddAuditEventAsync(
        BuildZync.Domain.Modules.Administration.AuditLogEvent auditEvent,
        CancellationToken cancellationToken = default) =>
        await dbContext.Set<BuildZync.Domain.Modules.Administration.AuditLogEvent>().AddAsync(auditEvent, cancellationToken);

    public async Task RevokeActiveSessionsAsync(string userId, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        var activeSessions = await dbContext.Set<AuthSession>()
            .Where(s => s.UserId == userId && s.RevokedAt == null)
            .ToListAsync(cancellationToken);

        foreach (var session in activeSessions)
        {
            session.RevokedAt = now;
        }
    }

    public async Task<StaffInvitationLookupResult?> FindStaffInvitationByTokenHashAsync(
        string tokenHash,
        CancellationToken cancellationToken = default)
    {
        var invitation = await dbContext.Set<StaffInvitation>()
            .SingleOrDefaultAsync(i => i.InviteTokenHash == tokenHash, cancellationToken);

        if (invitation is null)
        {
            return null;
        }

        var organisation = await dbContext.Organisations
            .AsNoTracking()
            .SingleOrDefaultAsync(o => o.Id == invitation.OrgId, cancellationToken);

        if (organisation is null)
        {
            return null;
        }

        var invitedBy = await dbContext.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(u => u.Id == invitation.InvitedByUserId, cancellationToken);

        var assignedProjectIds = StaffInvitation.ParseAssignedProjectIds(invitation.AssignedProjectIdsJson);
        return new StaffInvitationLookupResult(invitation, organisation, invitedBy, assignedProjectIds);
    }

    public async Task<IReadOnlyList<StaffInvitation>> ListStaffInvitationsByOrgAsync(
        string orgId,
        CancellationToken cancellationToken = default) =>
        await dbContext.Set<StaffInvitation>()
            .Where(i => i.OrgId == orgId)
            .OrderByDescending(i => i.CreatedAt)
            .ToListAsync(cancellationToken);

    public Task<StaffInvitation?> FindStaffInvitationByIdAsync(
        string invitationId,
        string orgId,
        CancellationToken cancellationToken = default) =>
        dbContext.Set<StaffInvitation>()
            .SingleOrDefaultAsync(i => i.Id == invitationId && i.OrgId == orgId, cancellationToken);

    public Task<StaffInvitation?> FindPendingStaffInvitationByEmailAsync(
        string orgId,
        string emailNormalized,
        CancellationToken cancellationToken = default) =>
        dbContext.Set<StaffInvitation>()
            .Where(i => i.OrgId == orgId && i.Email == emailNormalized && i.Status == "Pending")
            .OrderByDescending(i => i.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<User>> ListOrganisationFieldStaffUsersAsync(
        string orgId,
        CancellationToken cancellationToken = default) =>
        await dbContext.Users
            .Where(u => u.OrganisationId == orgId
                && (u.AccountCategory == AccountCategories.SiteSupervisor || u.AccountCategory == "SiteEngineer"))
            .OrderBy(u => u.FullName)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<BuildZync.Domain.Modules.Projects.Project>> ListOrganisationProjectsAsync(
        string orgId,
        CancellationToken cancellationToken = default) =>
        await dbContext.Projects
            .AsNoTracking()
            .Where(p => p.AwardedContractorOrgId == orgId)
            .OrderByDescending(p => p.UpdatedAt)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<StaffAssignment>> ListStaffAssignmentsByOrgAsync(
        string orgId,
        CancellationToken cancellationToken = default) =>
        await dbContext.Set<StaffAssignment>()
            .Where(a => a.OrgId == orgId)
            .OrderByDescending(a => a.AssignedAt)
            .ToListAsync(cancellationToken);

    public async Task AddStaffInvitationAsync(
        StaffInvitation invitation,
        CancellationToken cancellationToken = default) =>
        await dbContext.Set<StaffInvitation>().AddAsync(invitation, cancellationToken);

    public async Task AddStaffAssignmentAsync(
        StaffAssignment assignment,
        CancellationToken cancellationToken = default) =>
        await dbContext.Set<StaffAssignment>().AddAsync(assignment, cancellationToken);

    public async Task PersistInvitationAcceptanceAsync(
        StaffInvitation invitation,
        User user,
        bool isNewUser,
        OrganisationMembership? membership,
        IReadOnlyList<StaffAssignment>? assignments = null,
        IReadOnlyList<BuildZync.Domain.Modules.Projects.ProjectMembership>? projectMemberships = null,
        CancellationToken cancellationToken = default)
    {
        await using var tx = dbContext.Database.IsRelational()
            ? await dbContext.Database.BeginTransactionAsync(cancellationToken)
            : null;

        if (isNewUser)
        {
            dbContext.Users.Add(user);
        }

        if (membership is not null)
        {
            var hasActiveOrgMembership = await dbContext.Set<OrganisationMembership>()
                .AsNoTracking()
                .AnyAsync(
                    m => m.OrgId == membership.OrgId && m.UserId == membership.UserId && m.Status == "Active",
                    cancellationToken);
            if (!hasActiveOrgMembership)
            {
                dbContext.Set<OrganisationMembership>().Add(membership);
            }
        }

        if (assignments is { Count: > 0 })
        {
            dbContext.Set<StaffAssignment>().AddRange(assignments);
        }

        if (projectMemberships is { Count: > 0 })
        {
            foreach (var pm in projectMemberships)
            {
                var exists = await dbContext.Set<BuildZync.Domain.Modules.Projects.ProjectMembership>()
                    .AsNoTracking()
                    .AnyAsync(m => m.ProjectId == pm.ProjectId && m.UserId == pm.UserId && m.Status == "Active", cancellationToken);
                if (!exists)
                {
                    dbContext.Set<BuildZync.Domain.Modules.Projects.ProjectMembership>().Add(pm);
                }
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        if (tx is not null)
        {
            await tx.CommitAsync(cancellationToken);
        }
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.SaveChangesAsync(cancellationToken);
}
