namespace BuildZync.Domain.Modules.Administration;

public class VerificationDecisionHistory
{
    public required string Id { get; set; }

    public required string VerificationRequestId { get; set; }

    public required string OrgId { get; set; }

    public required string ActorAdminUserId { get; set; }

    public string? PriorState { get; set; }

    public required string ResultState { get; set; }

    public string? Reason { get; set; }

    public DateTimeOffset DecidedAt { get; set; }
}
