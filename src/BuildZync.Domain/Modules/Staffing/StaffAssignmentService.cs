namespace BuildZync.Domain.Modules.Staffing;

/// <summary>Auth-independent Supervisor↔project assignment grants (M4-03).</summary>
public static class StaffAssignmentService
{
    public static StaffingResult<StaffAssignment> Assign(
        Guid organisationId,
        Guid userId,
        Guid projectId,
        StaffAssignedRole role,
        Guid assignedByUserId,
        DateTimeOffset assignedAt,
        IReadOnlyList<StaffAssignment> existingForUser,
        Guid? assignmentId = null)
    {
        if (role != StaffAssignedRole.SiteSupervisor)
        {
            return StaffingResult<StaffAssignment>.Fail(
                StaffingErrorCode.RoleNotAllowed,
                "Only SiteSupervisor project assignments are enabled in M4-03.");
        }

        var duplicate = existingForUser.FirstOrDefault(a =>
            a.UserId == userId &&
            a.ProjectId == projectId &&
            a.IsLiveGrant);

        if (duplicate is not null)
        {
            return StaffingResult<StaffAssignment>.Fail(
                StaffingErrorCode.DuplicateActiveAssignment,
                $"User '{userId}' already has an active grant on project '{projectId}'.");
        }

        var assignment = new StaffAssignment(
            assignmentId ?? Guid.NewGuid(),
            organisationId,
            userId,
            projectId,
            role,
            assignedByUserId,
            IsActive: true,
            assignedAt);

        return StaffingResult<StaffAssignment>.Ok(assignment);
    }

    public static StaffingResult<StaffAssignment> Revoke(
        StaffAssignment assignment,
        DateTimeOffset revokedAt)
    {
        if (!assignment.IsLiveGrant)
        {
            return StaffingResult<StaffAssignment>.Fail(
                StaffingErrorCode.AssignmentNotActive,
                $"Assignment '{assignment.Id}' is already inactive/revoked.");
        }

        var revoked = assignment with
        {
            IsActive = false,
            RevokedAt = revokedAt
        };

        return StaffingResult<StaffAssignment>.Ok(revoked);
    }

    public static IReadOnlyList<Guid> ActiveProjectIds(
        Guid userId,
        IEnumerable<StaffAssignment> assignments) =>
        assignments
            .Where(a => a.UserId == userId && a.IsLiveGrant)
            .Select(a => a.ProjectId)
            .Distinct()
            .ToList();
}
