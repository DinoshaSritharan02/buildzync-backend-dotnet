namespace BuildZync.Domain.Modules.Staffing;

public static class StaffingErrorCode
{
    public const string InvalidInviteState = "STAFF_INVALID_INVITE_STATE";
    public const string InviteExpired = "STAFF_INVITE_EXPIRED";
    public const string InviteRevoked = "STAFF_INVITE_REVOKED";
    public const string RoleNotAllowed = "STAFF_ROLE_NOT_ALLOWED";
    public const string DuplicateActiveAssignment = "STAFF_DUPLICATE_ASSIGNMENT";
    public const string AssignmentNotActive = "STAFF_ASSIGNMENT_NOT_ACTIVE";
    public const string UnassignedSupervisor = "STAFF_UNASSIGNED_SUPERVISOR";
    public const string RevokedGrant = "STAFF_REVOKED_GRANT";
    public const string WrongOrganisation = "STAFF_WRONG_ORGANISATION";
}
