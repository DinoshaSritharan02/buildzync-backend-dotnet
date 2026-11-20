namespace BuildZync.Domain.Modules.Organisations;

public class StaffAssignment
{
    public required string Id { get; set; }

    public required string OrgId { get; set; }

    public required string UserId { get; set; }

    public required string ProjectId { get; set; }

    public required string AssignedRole { get; set; }

    public required string AssignedByUserId { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTimeOffset AssignedAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public string PermissionProfile { get; set; } = "{}";
}
