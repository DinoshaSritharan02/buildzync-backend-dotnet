namespace BuildZync.Domain.Modules.AdminGovernance;

public class AccountRestrictionRecord
{
    public required string Id { get; set; }

    public required string UserId { get; set; }

    public required string Action { get; set; }

    public required string PreviousState { get; set; }

    public required string NewState { get; set; }

    public required string Rationale { get; set; }

    public required string AdminUserId { get; set; }

    public required DateTimeOffset EffectiveFrom { get; set; }

    public DateTimeOffset? EffectiveUntil { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }
}
