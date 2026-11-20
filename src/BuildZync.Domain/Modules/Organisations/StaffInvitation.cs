namespace BuildZync.Domain.Modules.Organisations;

public class StaffInvitation
{
    public required string Id { get; set; }

    public required string OrgId { get; set; }

    public required string InvitedByUserId { get; set; }

    public required string Email { get; set; }

    public required string Phone { get; set; }

    public required string Role { get; set; }

    public required string FullName { get; set; }

    public required string Status { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? AcceptedAt { get; set; }

    public string? AcceptedUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public required string InviteTokenHash { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }
}
