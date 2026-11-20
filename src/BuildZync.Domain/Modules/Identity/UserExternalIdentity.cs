namespace BuildZync.Domain.Modules.Identity;

public class UserExternalIdentity
{
    public required string Id { get; set; }

    public required string UserId { get; set; }

    public required string ProviderCode { get; set; }

    public required string Issuer { get; set; }

    public required string Subject { get; set; }

    public string? EmailAtLink { get; set; }

    public bool EmailVerifiedAtLink { get; set; }

    public required string LinkMethod { get; set; }

    public string? LinkedByUserId { get; set; }

    public required DateTimeOffset LinkedAt { get; set; }

    public DateTimeOffset? LastAuthenticatedAt { get; set; }

    public string LinkStatus { get; set; } = "Active";

    public DateTimeOffset? RevokedAt { get; set; }

    public string? RevokedByUserId { get; set; }

    public long RowVersion { get; set; } = 1;
}
