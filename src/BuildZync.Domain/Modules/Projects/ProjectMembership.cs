namespace BuildZync.Domain.Modules.Projects;

public class ProjectMembership
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public required string UserId { get; set; }

    public string? OrgId { get; set; }

    public required string Role { get; set; }

    public string PermissionProfile { get; set; } = "{}";

    public required string Status { get; set; }

    public DateTimeOffset? StartsAt { get; set; }

    public DateTimeOffset? EndsAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
