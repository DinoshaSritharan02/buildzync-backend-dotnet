namespace BuildZync.Domain.Modules.Organisations;

public class OrganisationMembership
{
    public required string Id { get; set; }

    public required string OrgId { get; set; }

    public required string UserId { get; set; }

    public required string MembershipRole { get; set; }

    public required string Status { get; set; }

    public DateTimeOffset? JoinedAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }
}
