namespace BuildZync.Domain.Modules.Execution;

public class WorkPackage
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public required string Code { get; set; }

    public required string Title { get; set; }

    public string? Description { get; set; }

    public int DisplayOrder { get; set; } = 0;

    public DateTimeOffset CreatedAt { get; set; }
}
