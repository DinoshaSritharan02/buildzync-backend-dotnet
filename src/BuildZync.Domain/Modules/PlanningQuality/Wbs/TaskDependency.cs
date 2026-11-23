namespace BuildZync.Domain.Modules.PlanningQuality.Wbs;

/// <summary>
/// Directed scheduling edge: <paramref name="TaskId"/> depends on <paramref name="DependsOnTaskId"/>
/// (DB v3.2 T61 <c>task_dependencies</c>).
/// </summary>
public sealed record TaskDependency(
    Guid Id,
    Guid ProjectId,
    Guid TaskId,
    Guid DependsOnTaskId,
    TaskDependencyType DependencyType = TaskDependencyType.FinishStart);
