namespace BuildZync.Domain.Modules.Organisations;

public class OwnerSavedContractor
{
    public required string Id { get; set; }

    public required string OwnerUserId { get; set; }

    public required string OrgId { get; set; }

    public DateTimeOffset SavedAt { get; set; }
}
