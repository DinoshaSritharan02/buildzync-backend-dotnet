namespace BuildZync.Domain.Modules.Staffing;

/// <summary>Company staff invite (DB v3.2 T05). Auth-independent domain record.</summary>
public sealed record StaffInvitation(
    Guid Id,
    Guid OrganisationId,
    Guid InvitedByUserId,
    string Email,
    string Phone,
    string FullName,
    StaffAssignedRole Role,
    StaffInviteStatus Status,
    DateTimeOffset ExpiresAt,
    DateTimeOffset CreatedAt,
    string InviteTokenHash,
    DateTimeOffset? AcceptedAt = null,
    Guid? AcceptedUserId = null,
    DateTimeOffset? RevokedAt = null);
