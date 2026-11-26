namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>Staff invitation summary — never returns raw invite tokens.</summary>
public sealed record StaffInvitationDto(
    Guid InvitationId,
    Guid OrganisationId,
    string Email,
    string FullName,
    string AssignedRole,
    string Status,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset CreatedAtUtc);
