namespace BuildZync.Domain.Modules.Projects;

public class PrivateOwnerInvite
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public required string OrgId { get; set; }

    public required string OwnerEmail { get; set; }

    public required string OwnerPhone { get; set; }

    public required string Status { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public string? ClaimedByUserId { get; set; }

    public DateTimeOffset? ClaimedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public required string InviteTokenHash { get; set; }

    public DateTimeOffset? DeclinedAt { get; set; }

    public string? AcceptedIpHash { get; set; }
}
