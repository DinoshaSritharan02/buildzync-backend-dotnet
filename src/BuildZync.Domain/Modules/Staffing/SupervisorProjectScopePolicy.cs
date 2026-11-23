using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.Staffing;

/// <summary>
/// Supervisor-to-project scope enforcement (M4-03).
/// Unassigned Supervisors are denied; revoked grants are rejected immediately
/// even if a stale <see cref="ActorContext.AssignedProjectIds"/> still lists the project.
/// </summary>
public static class SupervisorProjectScopePolicy
{
    public static StaffingResult EnsureCanAccessProject(
        ActorContext actor,
        Guid projectId,
        IReadOnlyList<StaffAssignment> assignments,
        Guid? expectedOrganisationId = null)
    {
        if (actor.Role != ActorRole.SiteSupervisor)
        {
            // M4-03 scope gate is Supervisor-specific; other roles use their own policies.
            return StaffingResult.Ok();
        }

        if (expectedOrganisationId is Guid orgId &&
            actor.OrganisationId is Guid actorOrg &&
            actorOrg != orgId)
        {
            return StaffingResult.Fail(
                StaffingErrorCode.WrongOrganisation,
                $"Supervisor '{actor.UserId}' organisation does not match project org '{orgId}'.");
        }

        var grant = FindGrant(assignments, actor.UserId, projectId);

        if (grant is null)
        {
            return StaffingResult.Fail(
                StaffingErrorCode.UnassignedSupervisor,
                $"Supervisor '{actor.UserId}' has no assignment on project '{projectId}'.");
        }

        if (!grant.IsLiveGrant)
        {
            return StaffingResult.Fail(
                StaffingErrorCode.RevokedGrant,
                $"Supervisor '{actor.UserId}' grant on project '{projectId}' was revoked and is rejected immediately.");
        }

        if (expectedOrganisationId is Guid requiredOrg && grant.OrganisationId != requiredOrg)
        {
            return StaffingResult.Fail(
                StaffingErrorCode.WrongOrganisation,
                $"Supervisor grant organisation '{grant.OrganisationId}' does not match '{requiredOrg}'.");
        }

        return StaffingResult.Ok();
    }

    public static StaffingResult EnsureCanAccessProject(
        Guid supervisorUserId,
        Guid projectId,
        IReadOnlyList<StaffAssignment> assignments) =>
        EnsureCanAccessProject(
            new ActorContext(
                supervisorUserId,
                ActorRole.SiteSupervisor,
                OrganisationId: null,
                AssignedProjectIds: [],
                MfaVerified: false),
            projectId,
            assignments);

    private static StaffAssignment? FindGrant(
        IReadOnlyList<StaffAssignment> assignments,
        Guid userId,
        Guid projectId)
    {
        // Prefer live grant; otherwise return the most recent revoked row so callers get RevokedGrant.
        StaffAssignment? revoked = null;

        foreach (var assignment in assignments)
        {
            if (assignment.UserId != userId || assignment.ProjectId != projectId)
                continue;

            if (assignment.IsLiveGrant)
                return assignment;

            if (revoked is null ||
                (assignment.RevokedAt is DateTimeOffset a &&
                 revoked.RevokedAt is DateTimeOffset b &&
                 a > b) ||
                (assignment.RevokedAt is not null && revoked.RevokedAt is null))
            {
                revoked = assignment;
            }
        }

        return revoked;
    }
}
