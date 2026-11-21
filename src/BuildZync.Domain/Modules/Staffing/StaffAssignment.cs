namespace BuildZync.Domain.Modules.Staffing;

/// <summary>Supervisor/project grant (DB v3.2 T06). Revocation is immediate via <see cref="IsActive"/> + <see cref="RevokedAt"/>.</summary>
public sealed record StaffAssignment(
    Guid Id,
    Guid OrganisationId,
    Guid UserId,
    Guid ProjectId,
    StaffAssignedRole AssignedRole,
    Guid AssignedByUserId,
    bool IsActive,
    DateTimeOffset AssignedAt,
    DateTimeOffset? RevokedAt = null)
{
    public bool IsLiveGrant =>
        IsActive && RevokedAt is null;
}
