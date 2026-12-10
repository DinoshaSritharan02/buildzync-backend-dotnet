namespace BuildZync.Domain.Modules.Execution;

public class TaskDependency
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public required string TaskId { get; set; }

    public required string DependsOnTaskId { get; set; }

    public string DependencyType { get; set; } = "FinishStart";

    public DateTimeOffset CreatedAt { get; set; }
}
