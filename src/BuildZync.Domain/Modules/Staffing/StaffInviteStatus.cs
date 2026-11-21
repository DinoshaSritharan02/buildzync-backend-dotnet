namespace BuildZync.Domain.Modules.Staffing;

/// <summary>DB v3.2 T05 <c>staff_invitations.status</c>.</summary>
public enum StaffInviteStatus
{
    Pending = 0,
    Accepted = 1,
    Expired = 2,
    Revoked = 3
}
