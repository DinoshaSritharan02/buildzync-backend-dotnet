namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>Supervisor↔project grant (M4-03). Records only — no commercial payload.</summary>
public sealed record StaffAssignmentDto(
    Guid AssignmentId,
    Guid OrganisationId,
    Guid UserId,
    Guid ProjectId,
    string AssignedRole,
    Guid AssignedByUserId,
    bool IsActive,
    DateTimeOffset AssignedAtUtc,
    DateTimeOffset? RevokedAtUtc);
